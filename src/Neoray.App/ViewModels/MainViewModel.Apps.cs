using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Neoray.App.Services;
using Neoray.Engine.Models;

namespace Neoray.App.ViewModels;

/// <summary>A program on the Routing page: chosen, or running right now and offered.</summary>
public sealed record AppItem(string Path, string FileName, string Title, Bitmap? Icon)
{
    public bool HasIcon => Icon is not null;
    public bool ShowFileName => !Title.Equals(FileName, StringComparison.OrdinalIgnoreCase);

    /// <param name="path">Full path of the .exe, or only its file name.</param>
    public static AppItem From(string path)
    {
        var file = System.IO.Path.GetFileName(path);
        string? title = null;
        try
        {
            if (File.Exists(path))
                title = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // No description: the file name says enough.
        }
        return new AppItem(path, file, string.IsNullOrWhiteSpace(title) ? System.IO.Path.GetFileNameWithoutExtension(file) : title, AppIcons.Load(path));
    }
}

/// <summary>Routing page, Programs tab: which programs use the VPN and which skip it.</summary>
public partial class MainViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRouteSitesTab))]
    private bool _isRouteAppsTab;

    public bool IsRouteSitesTab => !IsRouteAppsTab;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAppsOff), nameof(IsAppsSkip), nameof(IsAppsOnly))]
    private AppRoutingMode _appRouting;

    public bool IsAppsOff => AppRouting == AppRoutingMode.Off;
    public bool IsAppsSkip => AppRouting == AppRoutingMode.Skip;
    public bool IsAppsOnly => AppRouting == AppRoutingMode.Only;

    public ObservableCollection<AppItem> RoutedApps { get; } = [];
    public bool HasRoutedApps => RoutedApps.Count > 0;

    private List<AppItem> _runningApps = [];
    [ObservableProperty] private string _appSearch = "";
    [ObservableProperty] private bool _isLoadingApps;

    /// <summary>Programs open now, without the chosen ones.</summary>
    public IReadOnlyList<AppItem> RunningApps => _runningApps
        .Where(a => !IsRouted(a.FileName))
        .Where(a => string.IsNullOrWhiteSpace(AppSearch)
                    || a.Title.Contains(AppSearch.Trim(), StringComparison.OrdinalIgnoreCase)
                    || a.FileName.Contains(AppSearch.Trim(), StringComparison.OrdinalIgnoreCase))
        .ToList();

    public bool NoRunningApps => !IsLoadingApps && RunningApps.Count == 0;

    /// <summary>What the page says about the current choice: why it has no effect, or what it does.</summary>
    public string AppsNote => IsAppsOff ? ""
        : !HasRoutedApps ? "Add a program below. Until then nothing changes."
        : IsRouteDirect ? "The mode in the other tab is “Everything direct”, so no program uses the VPN now."
        : "";

    public bool AppsNeedTun => !IsAppsOff && IsProxyMode;

    /// <summary>The choice is really in force: TUN mode, a program chosen, and a mode that uses the VPN.</summary>
    private bool AppsInForce => !IsAppsOff && HasRoutedApps && !IsRouteDirect && !IsProxyMode;

    private string ProgramsText => RoutedApps.Count == 1 ? RoutedApps[0].Title : Loc.F("{0} programs", RoutedApps.Count);

    private bool IsRouted(string file) => RoutedApps.Any(a => a.FileName.Equals(file, StringComparison.OrdinalIgnoreCase));

    partial void OnAppSearchChanged(string value) => NotifyRunningApps();

    private void NotifyRunningApps()
    {
        OnPropertyChanged(nameof(RunningApps));
        OnPropertyChanged(nameof(NoRunningApps));
    }

    private void NotifyApps()
    {
        OnPropertyChanged(nameof(HasRoutedApps));
        OnPropertyChanged(nameof(AppsNote));
        OnPropertyChanged(nameof(AppsNeedTun));
        NotifyRunningApps();
    }

    private void LoadApps(AppSettings s)
    {
        AppRouting = s.AppRouting;
        RoutedApps.Clear();
        foreach (var path in s.RoutedApps ?? [])
            RoutedApps.Add(AppItem.From(path));
        NotifyRoutingCard();
    }

    [RelayCommand]
    private async Task ShowRouteTabAsync(string tab)
    {
        IsRouteAppsTab = tab == "apps";
        if (IsRouteAppsTab)
            await RefreshRunningAppsAsync();
    }

    [RelayCommand]
    private async Task RefreshRunningAppsAsync()
    {
        if (IsLoadingApps) return;
        IsLoadingApps = true;
        NotifyRunningApps();
        try
        {
            _runningApps = await Task.Run(FindRunningApps);
        }
        finally
        {
            IsLoadingApps = false;
            NotifyRunningApps();
        }
    }

    /// <summary>
    /// Programs with a window first, then the rest that aren't part of Windows. Browsers and chat apps
    /// run many processes of one .exe; each .exe is listed once.
    /// </summary>
    private static List<AppItem> FindRunningApps()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var own = Path.GetFileName(Environment.ProcessPath) ?? "";
        var found = new Dictionary<string, (string Path, bool Window)>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.MainModule?.FileName is not { } path)
                        continue;
                    var file = Path.GetFileName(path);
                    var window = process.MainWindowHandle != IntPtr.Zero;
                    if (path.StartsWith(windows, StringComparison.OrdinalIgnoreCase)
                        || file.Equals(own, StringComparison.OrdinalIgnoreCase)
                        || file.ToLowerInvariant() is "neoray.exe" or "sing-box.exe" or "xray.exe" or "openvpn.exe")
                        continue;
                    if (!found.TryGetValue(file, out var known) || window && !known.Window)
                        found[file] = (path, window);
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException)
                {
                    // Ended meanwhile, or belongs to another account: not one to offer.
                }
            }
        }
        return found.Values.OrderByDescending(f => f.Window)
            .Select(f => (f.Window, Item: AppItem.From(f.Path)))
            .OrderByDescending(x => x.Window).ThenBy(x => x.Item.Title, StringComparer.CurrentCultureIgnoreCase)
            .Select(x => x.Item).ToList();
    }

    [RelayCommand]
    private async Task SetAppRoutingAsync(string mode)
    {
        if (!Enum.TryParse<AppRoutingMode>(mode, out var m) || m == AppRouting) return;
        AppRouting = m;
        await SaveAppsAsync();
    }

    /// <summary>Adds programs by path (a pick from the list, or .exe files chosen by hand).</summary>
    [RelayCommand]
    private Task AddRoutedAppAsync(string? path) => path is null ? Task.CompletedTask : AddRoutedAppsAsync([path]);

    public async Task AddRoutedAppsAsync(IEnumerable<string> paths)
    {
        var added = new List<AppItem>();
        foreach (var path in paths.Where(p => p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !IsRouted(Path.GetFileName(p))))
        {
            var item = _runningApps.FirstOrDefault(a => a.Path == path) ?? AppItem.From(path);
            RoutedApps.Add(item);
            added.Add(item);
        }
        if (added.Count == 0) return;
        // Someone who picks a program before a mode wants it to do something: skipping is the usual reason.
        if (IsAppsOff)
            AppRouting = AppRoutingMode.Skip;
        Toast(added.Count == 1
            ? Loc.F(IsAppsOnly ? "{0} goes through the VPN now" : "{0} skips the VPN now", added[0].Title)
            : Loc.F(IsAppsOnly ? "{0} programs go through the VPN now" : "{0} programs skip the VPN now", added.Count), "", ToastKind.Info);
        await SaveAppsAsync();
    }

    [RelayCommand]
    private async Task RemoveRoutedAppAsync(AppItem? app)
    {
        if (app is null || !RoutedApps.Remove(app)) return;
        await SaveAppsAsync();
    }

    private async Task SaveAppsAsync()
    {
        NotifyRoutingCard();
        var s = await _engine.GetSettingsAsync();
        bool InForce() => s.AppRouting != AppRoutingMode.Off && s.RoutedApps.Count > 0;
        var before = InForce();
        s.AppRouting = AppRouting;
        s.RoutedApps = RoutedApps.Select(a => a.Path).ToList();
        await _engine.SaveSettingsAsync(s);
        // Reconnect only when the tunnel really changes.
        if ((before || InForce()) && !IsRouteDirect && !IsProxyMode)
            await ApplyRoutingChangeAsync();
    }
}
