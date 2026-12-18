using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Neoray.App.Services;
using Neoray.Engine;
using Neoray.Engine.Models;
using Neoray.Protocols.Models;
using Neoray.Protocols.Parsing;
using QRCoder;

namespace Neoray.App.ViewModels;

/// <summary>Editable copy of one server, shown in the edit sheet (v2rayN-style form).</summary>
public sealed partial class ServerEditor : ObservableObject
{
    public ServerEditor(ProxyProfile p, string groupId)
    {
        Source = p;
        GroupId = groupId;
        Protocol = p.Type;
        _name = p.Name;
        _address = p.Address;
        _port = p.Port;
        _uuid = p.Uuid ?? "";
        _password = p.Password ?? "";
        _username = p.Username ?? "";
        _psk = VpnConfigParser.PskOf(p) ?? "";
        _encryption = p.Encryption ?? "";
        _flow = p.Flow ?? "";
        _network = string.IsNullOrWhiteSpace(p.Network) ? "tcp" : p.Network!;
        _security = string.IsNullOrWhiteSpace(p.Security) ? "none" : p.Security!;
        _sni = p.Sni ?? "";
        _fp = p.Fp ?? "";
        _alpn = p.Alpn ?? "";
        _publicKey = p.PublicKey ?? "";
        _shortId = p.ShortId ?? "";
        _spiderX = p.SpiderX ?? "";
        _path = (IsGrpc ? p.ServiceName ?? p.Path : p.Path) ?? "";
        _host = p.Host ?? "";
    }

    public ProxyProfile Source { get; }
    public string GroupId { get; }
    public ProtocolType Protocol { get; }
    public string ProtocolName => Protocol.ToString();

    [ObservableProperty] private string _name;
    [ObservableProperty] private string _address;
    [ObservableProperty] private int _port;
    [ObservableProperty] private string _uuid;
    [ObservableProperty] private string _password;
    [ObservableProperty] private string _username;
    [ObservableProperty] private string _psk;
    [ObservableProperty] private string _encryption;
    [ObservableProperty] private string _flow;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsGrpc), nameof(PathLabel), nameof(ShowHost))] private string _network;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsReality), nameof(ShowTlsFields))] private string _security;
    [ObservableProperty] private string _sni;
    [ObservableProperty] private string _fp;
    [ObservableProperty] private string _alpn;
    [ObservableProperty] private string _publicKey;
    [ObservableProperty] private string _shortId;
    [ObservableProperty] private string _spiderX;
    [ObservableProperty] private string _path;
    [ObservableProperty] private string _host;
    [ObservableProperty] private string _error = "";

    public static IReadOnlyList<string> Networks { get; } = ["tcp", "ws", "grpc", "httpupgrade", "xhttp", "h2", "kcp", "quic"];
    public static IReadOnlyList<string> Securities { get; } = ["none", "tls", "reality"];
    public static IReadOnlyList<string> Fingerprints { get; } = ["", "chrome", "firefox", "safari", "edge", "ios", "android", "random", "randomized"];
    public static IReadOnlyList<string> Flows { get; } = ["", "xtls-rprx-vision", "xtls-rprx-vision-udp443"];
    public static IReadOnlyList<string> VmessCiphers { get; } = ["auto", "aes-128-gcm", "chacha20-poly1305", "none", "zero"];
    public static IReadOnlyList<string> SsCiphers { get; } =
    [
        "aes-128-gcm", "aes-256-gcm", "chacha20-ietf-poly1305", "xchacha20-ietf-poly1305",
        "2022-blake3-aes-128-gcm", "2022-blake3-aes-256-gcm", "2022-blake3-chacha20-poly1305", "none",
    ];

    /// <summary>Protocols whose every field the writer understands; others edit name and endpoint only.</summary>
    public bool IsFullEdit => Protocol is ProtocolType.VLESS or ProtocolType.VMess or ProtocolType.Trojan
        or ProtocolType.Shadowsocks or ProtocolType.Hysteria2 or ProtocolType.TUIC or ProtocolType.Anytls
        || IsClassicVpn;

    /// <summary>OpenVPN and the Windows VPNs: a username and password, plus L2TP's pre-shared key.</summary>
    public bool IsClassicVpn => VpnConfigParser.IsCarrier(Protocol);
    public bool ShowUsername => IsClassicVpn;
    public bool ShowPsk => Protocol == ProtocolType.L2TP;
    public bool IsOpenVpn => Protocol == ProtocolType.OpenVPN;

    public bool ShowUuid => Protocol is ProtocolType.VLESS or ProtocolType.VMess or ProtocolType.TUIC;
    public string UuidLabel => Protocol == ProtocolType.TUIC ? "UUID" : "ID (UUID)";
    public bool ShowPassword => Protocol is ProtocolType.Trojan or ProtocolType.Shadowsocks or ProtocolType.Hysteria2
        or ProtocolType.TUIC or ProtocolType.Anytls || IsClassicVpn;
    public bool ShowVmessCipher => Protocol == ProtocolType.VMess;
    public bool ShowSsCipher => Protocol == ProtocolType.Shadowsocks;
    public bool ShowFlow => Protocol == ProtocolType.VLESS;
    public bool ShowTransport => Protocol is ProtocolType.VLESS or ProtocolType.VMess or ProtocolType.Trojan;
    public bool ShowSecurityPicker => ShowTransport;
    public bool ShowTlsFields => (ShowTransport && Security != "none") || Protocol is ProtocolType.Hysteria2 or ProtocolType.TUIC or ProtocolType.Anytls;
    public bool IsReality => ShowTransport && Security == "reality";
    public bool IsGrpc => string.Equals(Network, "grpc", StringComparison.OrdinalIgnoreCase);
    public bool ShowHost => !IsGrpc;
    public string PathLabel => IsGrpc ? "Service name" : "Path";
    public bool IsLimited => !IsFullEdit;

    private static string? WithPsk(string? extraJson, string? psk)
    {
        var o = (string.IsNullOrWhiteSpace(extraJson) ? null : System.Text.Json.Nodes.JsonNode.Parse(extraJson) as System.Text.Json.Nodes.JsonObject)
                ?? new System.Text.Json.Nodes.JsonObject();
        if (psk is null) o.Remove(VpnConfigParser.PskKey);
        else o[VpnConfigParser.PskKey] = psk;
        return o.Count == 0 ? null : o.ToJsonString();
    }

    public ProxyProfile ToProfile()
    {
        static string? N(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        var p = Source;
        var copy = new ProxyProfile
        {
            Id = p.Id,
            Type = p.Type,
            Name = Name.Trim(),
            Address = Address.Trim(),
            Port = Port,
            Uuid = ShowUuid ? N(Uuid) : p.Uuid,
            Password = ShowPassword ? N(Password) : p.Password,
            Username = ShowUsername ? N(Username) : p.Username,
            Encryption = ShowVmessCipher || ShowSsCipher ? N(Encryption) : p.Encryption,
            Flow = ShowFlow ? N(Flow) : p.Flow,
            Network = ShowTransport ? N(Network) : p.Network,
            Security = ShowSecurityPicker ? N(Security) : p.Security,
            Sni = ShowTlsFields ? N(Sni) : (IsFullEdit ? null : p.Sni),
            Fp = ShowTransport && ShowTlsFields ? N(Fp) : p.Fp,
            Alpn = ShowTlsFields ? N(Alpn) : p.Alpn,
            PublicKey = IsReality ? N(PublicKey) : (ShowTransport ? null : p.PublicKey),
            ShortId = IsReality ? N(ShortId) : (ShowTransport ? null : p.ShortId),
            SpiderX = IsReality ? N(SpiderX) : (ShowTransport ? null : p.SpiderX),
            Path = ShowTransport ? (IsGrpc ? null : N(Path)) : p.Path,
            ServiceName = ShowTransport ? (IsGrpc ? N(Path) : null) : p.ServiceName,
            Host = ShowTransport && ShowHost ? N(Host) : (ShowTransport ? null : p.Host),
            ExtraJson = ShowPsk ? WithPsk(p.ExtraJson, N(Psk)) : p.ExtraJson,
            RawShareLink = p.RawShareLink,
            GroupId = p.GroupId,
            LatencyMs = p.LatencyMs,
            Country = p.Country,
        };
        return copy;
    }
}

/// <summary>Editable subscription / group.</summary>
public sealed partial class GroupEditor(GroupEntity group) : ObservableObject
{
    public GroupEntity Source { get; } = group;
    public bool IsSubscription => Source.Type == GroupType.Subscription;
    [ObservableProperty] private string _name = group.Name;
    [ObservableProperty] private string _url = group.Url ?? "";
    [ObservableProperty] private decimal _autoUpdateMinutes = group.AutoUpdateMinutes;
    [ObservableProperty] private string _error = "";

    /// <summary>Second step of Remove: the sheet shows what will be deleted and asks once more.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditing))]
    [NotifyPropertyChangedFor(nameof(SheetTitle))]
    private bool _confirmingDelete;

    public string SheetTitle => ConfirmingDelete
        ? (IsSubscription ? "Remove subscription" : "Remove group")
        : (IsSubscription ? "Edit subscription" : "Edit group");

    public bool IsEditing => !ConfirmingDelete;

    /// <summary>Servers that go with the group.</summary>
    public int ServerCount { get; init; }

    public string DeleteWarning =>
        (IsSubscription ? $"Remove the subscription \"{Source.Name}\"" : $"Remove the group \"{Source.Name}\"")
        + (ServerCount == 1 ? " and its 1 server?" : $" and its {ServerCount} servers?")
        + (IsSubscription ? " Neoray stops updating it. You can add the link again later." : " This can't be undone.");
}

/// <summary>
/// v2rayN-style server and subscription actions: edit, share (QR + link), copy, duplicate.
/// </summary>
public partial class MainViewModel
{
    /// <summary>Set by the window: writes text to the system clipboard.</summary>
    public Func<string, Task>? WriteClipboard { get; set; }

    [ObservableProperty] private ServerEditor? _editor;
    [ObservableProperty] private bool _isEditSheetOpen;

    [ObservableProperty] private GroupEditor? _groupEditor;
    [ObservableProperty] private bool _isGroupSheetOpen;

    [ObservableProperty] private bool _isShareSheetOpen;
    [ObservableProperty] private string _shareTitle = "";
    [ObservableProperty] private string _shareText = "";
    [ObservableProperty] private string _shareHint = "";
    [ObservableProperty] private Bitmap? _shareQr;
    [ObservableProperty] private bool _shareHasQr;

    public ObservableCollection<string> EditNetworks { get; } = new(ServerEditor.Networks);

    private async Task<ProxyProfile?> LoadProxyAsync(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        var entity = await _engine.Database.GetProfileAsync(id);
        if (entity is null) return null;
        var p = ProfileMapper.ToProxyProfile(entity);
        p.Name = entity.Name;
        return p;
    }

    // ── servers ────────────────────────────────────────────────────────────

    [RelayCommand]
    private async Task EditProfileAsync(string? id)
    {
        if (await GuardProtectedProfileAsync(id)) return;
        var entity = string.IsNullOrEmpty(id) ? null : await _engine.Database.GetProfileAsync(id);
        if (entity is null) return;
        var proxy = ProfileMapper.ToProxyProfile(entity);
        proxy.Name = entity.Name; // the list shows the entity name; keep the form in step with it
        Editor = new ServerEditor(proxy, entity.GroupId);
        IsEditSheetOpen = true;
    }

    [RelayCommand]
    private async Task SaveProfileEditAsync()
    {
        var ed = Editor;
        if (ed is null) return;
        if (string.IsNullOrWhiteSpace(ed.Address) || ed.Port is < 1 or > 65535)
        {
            ed.Error = "Enter an address and a port between 1 and 65535.";
            return;
        }

        try
        {
            var edited = ed.ToProfile();
            var link = ShareLinkWriter.Write(edited);
            // Re-read the written link so the stored profile is exactly what the link says.
            var final = link is null ? edited : ShareLinkParser.Parse(link) ?? edited;
            final.Id = edited.Id;
            final.LatencyMs = edited.LatencyMs;
            final.RawShareLink = link ?? edited.RawShareLink;
            if (string.IsNullOrWhiteSpace(final.Name)) final.Name = edited.Name;

            await _engine.Database.UpsertProfileAsync(ProfileMapper.FromProxyProfile(final, ed.GroupId));
            IsEditSheetOpen = false;
            await RefreshListsAsync();
            Toast("Server saved", final.Name);

            if (IsConnected && SelectedProfileId == final.Id)
            {
                await _engine.DisconnectAsync();
                await _engine.ConnectAsync(final.Id);
            }
        }
        catch (Exception ex)
        {
            ed.Error = ex.Message;
            FileLog.Write("edit", ex.ToString());
        }
    }

    [RelayCommand]
    private void CloseSheets()
    {
        IsEditSheetOpen = false;
        IsGroupSheetOpen = false;
        IsShareSheetOpen = false;
        IsUpdateSheetOpen = false;
        IsLockSheetOpen = false;
    }

    [RelayCommand]
    private async Task ShareProfileAsync(string? id)
    {
        if (await GuardProtectedProfileAsync(id)) return;
        var p = await LoadProxyAsync(id);
        var link = p is null ? null : ShareLinkWriter.ShareLink(p);
        if (string.IsNullOrEmpty(link))
        {
            Toast("Can't share this server", "It has no share link.");
            return;
        }
        OpenShare(p!.Name, link, "Scan with v2rayNG, Hiddify, Streisand or Neoray on another device.");
    }

    [RelayCommand]
    private async Task CopyProfileLinkAsync(string? id)
    {
        if (await GuardProtectedProfileAsync(id)) return;
        var p = await LoadProxyAsync(id);
        var link = p is null ? null : ShareLinkWriter.ShareLink(p);
        if (string.IsNullOrEmpty(link)) return;
        await CopyAsync(link, "Link copied", p!.Name);
    }

    [RelayCommand]
    private async Task DuplicateProfileAsync(string? id)
    {
        if (await GuardProtectedProfileAsync(id)) return;
        var entity = string.IsNullOrEmpty(id) ? null : await _engine.Database.GetProfileAsync(id);
        if (entity is null) return;
        var p = ProfileMapper.ToProxyProfile(entity);
        p.Id = Guid.NewGuid().ToString("N");
        p.Name += " (copy)";
        p.RawShareLink = ShareLinkWriter.Write(p) ?? p.RawShareLink;
        await _engine.Database.UpsertProfileAsync(ProfileMapper.FromProxyProfile(p, entity.GroupId));
        await RefreshListsAsync();
        Toast("Server duplicated", p.Name);
    }

    // ── groups / subscriptions ─────────────────────────────────────────────

    [RelayCommand]
    private async Task EditGroupAsync(string? groupId)
    {
        var g = string.IsNullOrEmpty(groupId) ? null : await _engine.Database.GetGroupAsync(groupId);
        if (g is null) return;
        GroupEditor = new GroupEditor(g);
        IsGroupSheetOpen = true;
    }

    public bool IsSubscriptionGroup(string groupId) =>
        Groups.Any(g => g.Id == groupId && g.Type == nameof(GroupType.Subscription));

    /// <summary>Right-click "Remove": opens the group sheet straight on the confirm step.</summary>
    [RelayCommand]
    private async Task RemoveGroupAsync(string? groupId)
    {
        var g = string.IsNullOrEmpty(groupId) ? null : await _engine.Database.GetGroupAsync(groupId);
        if (g is null) return;
        GroupEditor = new GroupEditor(g) { ServerCount = Profiles.Count(p => p.GroupId == g.Id), ConfirmingDelete = true };
        IsGroupSheetOpen = true;
    }

    [RelayCommand]
    private void AskRemoveGroup()
    {
        if (GroupEditor is { } ed)
            GroupEditor = new GroupEditor(ed.Source) { ServerCount = Profiles.Count(p => p.GroupId == ed.Source.Id), ConfirmingDelete = true };
    }

    [RelayCommand]
    private void CancelRemoveGroup()
    {
        if (GroupEditor is { } ed)
            ed.ConfirmingDelete = false;
    }

    [RelayCommand]
    private async Task ConfirmRemoveGroupAsync()
    {
        var ed = GroupEditor;
        if (ed is null) return;
        var g = ed.Source;

        var selectedInGroup = SelectedProfileId is { } sel && Profiles.Any(p => p.Id == sel && p.GroupId == g.Id);
        if (IsConnected && selectedInGroup)
        {
            ed.Error = "You're connected to a server in this group. Disconnect first, then remove it.";
            ed.ConfirmingDelete = false;
            return;
        }

        try
        {
            await _engine.Subscriptions.DeleteAsync(g.Id);
            IsGroupSheetOpen = false;
            if (selectedInGroup)
                SelectedProfileId = null;
            await RefreshListsAsync();
            await SelectFirstIfNoneAsync();
            Toast(ed.IsSubscription ? "Subscription removed" : "Group removed",
                ed.ServerCount == 1 ? $"{g.Name}: 1 server removed" : $"{g.Name}: {ed.ServerCount} servers removed");
        }
        catch (Exception ex)
        {
            ed.Error = ex.Message;
            ed.ConfirmingDelete = false;
        }
    }

    [RelayCommand]
    private async Task SaveGroupEditAsync()
    {
        var ed = GroupEditor;
        if (ed is null) return;
        if (string.IsNullOrWhiteSpace(ed.Name))
        {
            ed.Error = "Give the group a name.";
            return;
        }
        if (ed.IsSubscription && !(Uri.TryCreate(ed.Url.Trim(), UriKind.Absolute, out var u) && u.Scheme is "http" or "https"))
        {
            ed.Error = "Enter a full http(s) subscription URL.";
            return;
        }

        var g = ed.Source;
        var urlChanged = ed.IsSubscription && !string.Equals(g.Url, ed.Url.Trim(), StringComparison.Ordinal);
        g.Name = ed.Name.Trim();
        if (ed.IsSubscription) g.Url = ed.Url.Trim();
        g.AutoUpdateMinutes = (int)Math.Clamp(ed.AutoUpdateMinutes, 0, 10080);
        await _engine.Database.UpsertGroupAsync(g);
        IsGroupSheetOpen = false;
        await RefreshListsAsync();
        Toast(ed.IsSubscription ? "Subscription saved" : "Group saved",
            urlChanged ? "Press Update to fetch servers from the new URL." : g.Name);
    }

    [RelayCommand]
    private async Task ShareGroupAsync(string? groupId)
    {
        if (GuardProtectedGroup(groupId)) return;
        var g = string.IsNullOrEmpty(groupId) ? null : await _engine.Database.GetGroupAsync(groupId);
        if (g?.Type == GroupType.Subscription && !string.IsNullOrWhiteSpace(g.Url))
        {
            OpenShare(g.Name, g.Url!, "Subscription URL. Anyone with it gets every server and future updates.");
            return;
        }
        var links = await GroupLinksAsync(groupId);
        if (links.Count == 0)
        {
            Toast("Nothing to share", "This group has no servers with a share link.");
            return;
        }
        OpenShare(g?.Name ?? "All servers", string.Join('\n', links),
            links.Count == 1 ? "1 server." : $"{links.Count} servers, one link per line.");
    }

    [RelayCommand]
    private async Task CopyGroupLinksAsync(string? groupId)
    {
        if (GuardProtectedGroup(groupId)) return;
        var links = await GroupLinksAsync(groupId);
        if (links.Count == 0) return;
        await CopyAsync(string.Join('\n', links), "Links copied", links.Count == 1 ? "1 server" : $"{links.Count} servers");
    }

    private async Task<List<string>> GroupLinksAsync(string? groupId)
    {
        var all = await _engine.Database.ListProfilesAsync();
        return all.Where(e => (string.IsNullOrEmpty(groupId) || groupId == "__all__" || e.GroupId == groupId) && !IsProtectedGroup(e.GroupId))
            .Select(e => ShareLinkWriter.ShareLink(ProfileMapper.ToProxyProfile(e)))
            .OfType<string>()
            .ToList();
    }

    // ── share sheet ────────────────────────────────────────────────────────

    [RelayCommand]
    private async Task CopyShareTextAsync() => await CopyAsync(ShareText, "Copied", ShareTitle);

    private void OpenShare(string title, string text, string hint)
    {
        ShareTitle = title;
        ShareText = text;
        ShareHint = hint;
        ShareQr = MakeQr(text);
        ShareHasQr = ShareQr is not null;
        if (!ShareHasQr)
            ShareHint = "Too long for a QR code; copy the text instead.";
        IsShareSheetOpen = true;
    }

    private static Bitmap? MakeQr(string text)
    {
        // A QR code tops out around 2.9 KB; dense ones are unreadable well before that.
        if (string.IsNullOrEmpty(text) || text.Length > 1800)
            return null;
        try
        {
            using var gen = new QRCodeGenerator();
            using var data = gen.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
            var png = new PngByteQRCode(data).GetGraphic(8, [17, 24, 39], [255, 255, 255], drawQuietZones: true);
            using var ms = new MemoryStream(png);
            return new Bitmap(ms);
        }
        catch (Exception ex)
        {
            FileLog.Write("share", "QR failed: " + ex.Message);
            return null;
        }
    }

    private async Task CopyAsync(string text, string title, string body)
    {
        if (WriteClipboard is null) return;
        try
        {
            await WriteClipboard(text);
            Toast(title, body);
        }
        catch (Exception ex)
        {
            Toast("Couldn't copy", ex.Message);
        }
    }
}
