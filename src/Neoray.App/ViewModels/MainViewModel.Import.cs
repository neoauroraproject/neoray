using Neoray.App.Services;
using System.Collections.Specialized;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Neoray.Engine.Locking;
using Neoray.Protocols.Parsing;
using Neoray.Engine.Models;

namespace Neoray.App.ViewModels;

/// <summary>
/// One-step import for non-technical users: Ctrl+V anywhere, a "Paste" button, drag and drop,
/// or the Add sheet. The same entry point accepts share links, whole lists, raw subscription
/// bodies and subscription URLs, and reports the result in a toast.
/// </summary>
public partial class MainViewModel
{
    private CancellationTokenSource? _toastCts;

    [ObservableProperty] private bool _isAddSheetOpen;
    [ObservableProperty] private bool _isImporting;

    /// <summary>Set by the window: reads the system clipboard as text.</summary>
    public Func<Task<string?>>? ReadClipboard { get; set; }

    /// <summary>Files copied in Explorer (Ctrl+C on an .ovpn), set by the window.</summary>
    public Func<Task<IReadOnlyList<string>>>? ReadClipboardFiles { get; set; }

    public bool HasProfiles => Profiles.Count > 0;
    public string ServerCountText => Profiles.Count == 1 ? Loc.T("1 server") : Loc.F("{0} servers", Profiles.Count);

    /// <summary>What the Add sheet will do with the text that is in it right now.</summary>
    public string ImportDetection
    {
        get
        {
            if (LockedConfig.IsLockedLink(ImportText))
                return ImportNeedsPassword
                    ? "Locked config: enter its password below"
                    : "Locked config: only Neoray can open it";
            if (_engine.Services.TryParse(ImportText, out var service))
                return $"{service.Provider.Name} code: your service will be added and kept up to date";
            var kind = Classify(ImportText, out var count);
            if (kind == ImportKind.ConfigFile && VpnConfigParser.ParseConfigFile(ImportText) is { } file)
                return file.Type == Neoray.Protocols.Models.ProtocolType.OpenVPN
                    ? $"OpenVPN config: {file.Address}. Add a username and password afterwards if it needs one"
                    : $"WireGuard config: {file.Address}";
            return kind switch
            {
                ImportKind.Subscription => "Subscription link: servers will be fetched and kept up to date",
                ImportKind.Links => count == 1 ? "1 server link found" : $"{count} server links found",
                ImportKind.Unknown => "Paste server links, a subscription URL, or a whole .ovpn / WireGuard .conf file",
                _ => "",
            };
        }
    }

    public bool ImportIsSubscription => Classify(ImportText, out _) == ImportKind.Subscription;
    public bool ImportLooksValid => Classify(ImportText, out _) is ImportKind.Links or ImportKind.Subscription or ImportKind.Unknown or ImportKind.ConfigFile
                                    && !string.IsNullOrWhiteSpace(ImportText);

    /// <summary>0..270° sweep for the speed gauge (200 Mbps = full).</summary>
    public double SpeedSweep => Math.Clamp(SpeedMbps / GaugeMax, 0, 1) * 270;

    public bool IsRouteSmart => RoutingMode == RoutingMode.Smart;
    public bool IsRouteGlobal => RoutingMode == RoutingMode.Global;
    public bool IsRouteDirect => RoutingMode == RoutingMode.Direct;

    /// <summary>Selected server name without flag-emoji letters.</summary>
    public string SelectedServerDisplay => ProfileRow.StripFlags(SelectedServerName);

    partial void OnSelectedServerNameChanged(string value)
    {
        OnPropertyChanged(nameof(SelectedServerDisplay));
        OnPropertyChanged(nameof(ConnectTargetText));
    }

    partial void OnImportTextChanged(string value)
    {
        OnPropertyChanged(nameof(ImportDetection));
        OnPropertyChanged(nameof(ImportIsSubscription));
        OnPropertyChanged(nameof(ImportLooksValid));
        OnPropertyChanged(nameof(ImportIsLocked));
        OnPropertyChanged(nameof(ImportNeedsPassword));
    }

    partial void OnSpeedMbpsChanged(double value)
    {
        OnPropertyChanged(nameof(SpeedSweep));
        OnPropertyChanged(nameof(GaugeMax));
        OnPropertyChanged(nameof(GaugeMaxText));
    }

    partial void OnRoutingModeChanged(RoutingMode value)
    {
        OnPropertyChanged(nameof(IsRouteSmart));
        OnPropertyChanged(nameof(IsRouteGlobal));
        OnPropertyChanged(nameof(IsRouteDirect));
    }

    private void InitImport()
    {
        Profiles.CollectionChanged += OnProfilesChanged;
    }

    private void OnProfilesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        OnPropertyChanged(nameof(HasProfiles));
        OnPropertyChanged(nameof(ServerCountText));
    }

    [RelayCommand]
    private void OpenAddSheet() => IsAddSheetOpen = true;

    [RelayCommand]
    private void CloseAddSheet() => IsAddSheetOpen = false;

    /// <summary>Reads the clipboard and imports whatever is in it.</summary>
    [RelayCommand]
    private async Task PasteClipboardAsync()
    {
        string? text = null;
        try
        {
            if (ReadClipboard is not null)
                text = await ReadClipboard();
        }
        catch
        {
            // Clipboard can be locked by another app for a moment.
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            IReadOnlyList<string> files = [];
            try
            {
                if (ReadClipboardFiles is not null)
                    files = await ReadClipboardFiles();
            }
            catch
            {
                // As above.
            }
            if (files.Count > 0)
            {
                if (await ImportFilesAsync(files))
                    IsAddSheetOpen = false;
                return;
            }
            Toast("Clipboard is empty", "Copy a server link, a subscription URL or a config file first, then press Ctrl+V.");
            return;
        }

        if (IsAddSheetOpen)
        {
            ImportText = text.Trim();
            return;
        }

        await ImportFromTextAsync(text);
    }

    [RelayCommand]
    private async Task AddFromSheetAsync()
    {
        if (await ImportFromTextAsync(ImportText))
        {
            ImportText = "";
            SubscriptionName = "";
            IsAddSheetOpen = false;
        }
    }

    /// <summary>File types the Choose file button offers (anything else can still be dropped).</summary>
    public static readonly string[] ImportFilePatterns = ["*.neoray", "*.ovpn", "*.conf", "*.txt", "*.json", "*.yaml", "*.yml"];

    /// <summary>
    /// Imports dropped, picked, copied or double-clicked files. A locked <c>.neoray</c> file opens as
    /// a protected server (asking for its password if it has one); each OpenVPN / WireGuard config
    /// becomes one server named after its file; other files are read as lists of links.
    /// </summary>
    public async Task<bool> ImportFilesAsync(IEnumerable<string> paths)
    {
        var parts = new List<string>();
        var locks = new List<string>();
        var problems = new List<string>();
        foreach (var path in paths.Take(20))
        {
            var name = Path.GetFileName(path);
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists)
                {
                    problems.Add($"{name} is a folder or is gone");
                    continue;
                }
                if (info.Length > 2_000_000)
                {
                    problems.Add($"{name} is too big for a config");
                    continue;
                }
                var bytes = await File.ReadAllBytesAsync(path);
                if (LockedFile.ToLink(bytes) is { } locked)
                {
                    locks.Add(locked);
                    continue;
                }
                if (path.EndsWith(LockedFile.Extension, StringComparison.OrdinalIgnoreCase))
                {
                    problems.Add($"{name} is damaged or not a Neoray locked config");
                    continue;
                }
                var content = await File.ReadAllTextAsync(path); // detects UTF-8/16 BOMs like before
                parts.Add(VpnConfigParser.ParseConfigFile(content, Path.GetFileNameWithoutExtension(path))?.RawShareLink ?? content);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                problems.Add($"{name} couldn't be read");
            }
        }

        if (parts.Count == 0 && locks.Count == 0)
        {
            Toast("Couldn't add that file",
                problems.Count > 0 ? string.Join("; ", problems) + "." : "Choose a .neoray, .ovpn, .conf or text file with links.");
            return false;
        }
        if (problems.Count > 0)
            Toast("Some files were skipped", string.Join("; ", problems) + ".");

        var added = false;
        if (parts.Count > 0)
            added = await ImportFromTextAsync(string.Join('\n', parts));
        // Locked files one at a time: one that needs a password stops here and waits in the Add sheet.
        foreach (var locked in locks)
        {
            if (!await ImportLockedAsync(locked))
                break;
            added = true;
        }
        return added;
    }

    /// <summary>Imports links, lists or a subscription URL. Returns true when something was added.</summary>
    public async Task<bool> ImportFromTextAsync(string? text)
    {
        text = text?.Trim() ?? "";
        if (text.Length == 0)
        {
            Toast("Nothing to import", "Paste a server link or a subscription URL.");
            return false;
        }

        if (IsImporting)
            return false;

        IsImporting = true;
        try
        {
            if (await TryImportProtectedAsync(text) is { } handled)
                return handled;

            if (Classify(text, out _) == ImportKind.Subscription)
            {
                var url = text.Trim();
                var name = string.IsNullOrWhiteSpace(SubscriptionName) ? SubscriptionNameFrom(url) : SubscriptionName.Trim();
                var minutes = AutoUpdateMinutes > 0 ? AutoUpdateMinutes : 360;
                var before = Profiles.Count;
                await _engine.ImportSubscriptionAsync(name, url, minutes);
                await RefreshListsAsync();
                var added = Math.Max(0, Profiles.Count - before);
                Toast("Subscription added", added > 0
                    ? $"{name}: {added} server{(added == 1 ? "" : "s")} ready. Updates every {minutes / 60.0:0.#} h."
                    : $"{name} was saved. It returned no servers yet; try Refresh later.");
                await SelectFirstIfNoneAsync();
                return true;
            }

            var list = await _engine.ImportAsync(text);
            if (list.Count == 0)
            {
                Toast("No servers found", "Nothing Neoray can use: paste server links, a subscription URL, or an OpenVPN / WireGuard config file.");
                return false;
            }

            await RefreshListsAsync();
            if (string.IsNullOrEmpty(SelectedProfileId))
            {
                SelectedProfileId = list[0].Id;
                await _engine.SelectProfileAsync(list[0].Id);
                await RefreshSelectedLabelAsync();
            }

            Toast(list.Count == 1 ? "Server added" : $"{list.Count} servers added",
                list.Count == 1 ? list[0].Name : "They're in your list, ready to connect.");
            return true;
        }
        catch (Exception ex)
        {
            Toast("Couldn't import", ex.Message);
            return false;
        }
        finally
        {
            IsImporting = false;
        }
    }

    private async Task SelectFirstIfNoneAsync()
    {
        if (!string.IsNullOrEmpty(SelectedProfileId) || Profiles.Count == 0)
            return;
        SelectedProfileId = Profiles[0].Id;
        await _engine.SelectProfileAsync(Profiles[0].Id);
        await RefreshSelectedLabelAsync();
    }

    [RelayCommand]
    private async Task DeleteProfileAsync(string? id)
    {
        if (string.IsNullOrEmpty(id))
            return;
        if (IsConnected && id == SelectedProfileId)
        {
            Toast("Server is in use", "Disconnect first, then remove it.");
            return;
        }

        try
        {
            await _engine.Database.DeleteProfileAsync(id);
            if (id == SelectedProfileId)
                SelectedProfileId = null;
            await RefreshListsAsync();
            Toast("Server removed", "");
        }
        catch (Exception ex)
        {
            Toast("Couldn't remove server", ex.Message);
        }
    }

    /// <summary>Short message that hides itself; reuses the notice card.</summary>
    public void Toast(string title, string body)
    {
        ShowNotice(title, body, false);
        _toastCts?.Cancel();
        var cts = new CancellationTokenSource();
        _toastCts = cts;
        _ = Task.Delay(TimeSpan.FromSeconds(4.5), cts.Token).ContinueWith(t =>
        {
            if (!t.IsCanceled)
                Dispatcher.UIThread.Post(() =>
                {
                    if (!NoticeCanDownload)
                        HasNotice = false;
                });
        }, TaskScheduler.Default);
    }

    private enum ImportKind { Empty, Links, Subscription, Unknown, ConfigFile }

    private static readonly string[] Schemes =
        ["vless://", "vmess://", "trojan://", "ss://", "ssr://", "hy2://", "hysteria2://", "hysteria://", "tuic://", "wireguard://", "wg://", "anytls://", "socks://",
         "openvpn://", "ovpn://", "l2tp://", "ikev2://", "sstp://", "pptp://", "http://", "https://"];

    private static ImportKind Classify(string? text, out int links)
    {
        links = 0;
        if (string.IsNullOrWhiteSpace(text))
            return ImportKind.Empty;

        if (VpnConfigParser.LooksLikeWireGuardConf(text) || VpnConfigParser.LooksLikeOpenVpnConfig(text))
        {
            links = 1;
            return ImportKind.ConfigFile;
        }

        var lines = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length == 1
            && Uri.TryCreate(lines[0], UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            && !lines[0].Contains(' '))
            return ImportKind.Subscription;

        foreach (var l in lines)
        {
            if (Schemes.Take(Schemes.Length - 2).Any(s => l.StartsWith(s, StringComparison.OrdinalIgnoreCase)))
                links++;
        }

        // Base64 subscription bodies don't show their links until decoded; the engine handles them.
        return links > 0 ? ImportKind.Links : ImportKind.Unknown;
    }

    private static string SubscriptionNameFrom(string url)
    {
        try
        {
            var host = new Uri(url).Host;
            return host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host;
        }
        catch
        {
            return "Subscription";
        }
    }
}
