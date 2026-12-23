using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Neoray.App.Services;
using Neoray.Engine;
using Neoray.Engine.Models;
using Neoray.Engine.Services;
using Neoray.Protocols.Models;
using Neoray.Protocols.Parsing;
using QRCoder;

namespace Neoray.App.ViewModels;

/// <summary>Editable copy of one server, shown in the edit sheet (v2rayN-style form).</summary>
public sealed partial class ServerEditor : ObservableObject
{
    public ServerEditor(ProxyProfile p, string groupId, bool isNew = false)
    {
        Source = p;
        GroupId = groupId;
        IsNew = isNew;
        _protocol = p.Type;
        _name = p.Name;
        _address = p.Address;
        _port = p.Port;
        _uuid = p.Uuid ?? "";
        _password = p.Password ?? "";
        _username = p.Username ?? "";
        _psk = VpnConfigParser.PskOf(p) ?? "";
        // An L2TP server without a key signs IPsec in with a certificate; a new one starts on a key.
        _ipsecUsesCertificate = p.Type == ProtocolType.L2TP && !isNew && string.IsNullOrEmpty(_psk);
        _pppAuth = PppAuthLabel(VpnConfigParser.PppAuthOf(p));
        _encryptionLevel = EncryptionLabel(VpnConfigParser.EncryptionOf(p));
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
        _allowInsecure = ExtraJson.IsInsecure(p);
    }

    public ProxyProfile Source { get; }
    public string GroupId { get; }

    /// <summary>A server typed in by hand (Add servers → Enter details): its type can still change.</summary>
    public bool IsNew { get; }

    public string SheetTitle => IsNew ? "New server" : "Edit server";
    public string SheetSubtitle => IsNew
        ? "Enter the details your provider gave you. Windows connects these itself: nothing to install."
        : Neoray.App.Services.Loc.F("{0} · changes are saved into the share link too", ProtocolName);
    public string SaveText => IsNew ? "Add server" : "Save";

    [ObservableProperty] private ProtocolType _protocol;
    public string ProtocolName => Protocol switch
    {
        ProtocolType.L2TP => "L2TP/IPsec",
        _ => Protocol.ToString(),
    };

    /// <summary>Types a new server can be: the ones Windows dials itself.</summary>
    public static IReadOnlyList<ProtocolType> NewProtocols { get; } = [ProtocolType.L2TP, ProtocolType.IKEv2, ProtocolType.SSTP, ProtocolType.PPTP];

    partial void OnProtocolChanged(ProtocolType oldValue, ProtocolType newValue)
    {
        // The port follows the type unless it was typed in.
        if (Port == VpnConfigParser.DefaultPort(oldValue) || Port <= 0)
            Port = VpnConfigParser.DefaultPort(newValue);
        EncryptionLevel = EncryptionLabel(VpnConfigParser.DefaultEncryption(newValue));
        OnPropertyChanged(string.Empty); // every Show* flag depends on the type
    }

    // ── L2TP/IPsec and the other Windows VPNs ──────────────────────────────

    public static IReadOnlyList<string> PppAuthChoices { get; } = ["MS-CHAP v2", "CHAP", "PAP"];
    public static IReadOnlyList<string> EncryptionChoices { get; } = ["Optional", "Required", "Maximum"];

    private static string PppAuthLabel(string value) => value switch { "pap" => "PAP", "chap" => "CHAP", _ => "MS-CHAP v2" };
    private static string PppAuthValue(string? label) => label switch { "PAP" => "pap", "CHAP" => "chap", _ => "mschapv2" };
    private static string EncryptionLabel(string value) => value switch { "maximum" => "Maximum", "required" => "Required", _ => "Optional" };
    private static string EncryptionValue(string? label) => (label ?? "Optional").ToLowerInvariant();

    /// <summary>Sign-in method inside the tunnel (PPP): MS-CHAP v2, CHAP or PAP.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(PppNote))] private string _pppAuth;

    /// <summary>PPP data encryption: Optional, Required or Maximum.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(PppNote))] private string _encryptionLevel;

    /// <summary>L2TP: IPsec signs in with the server's certificate instead of a pre-shared key.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IpsecUsesPsk), nameof(ShowPsk))]
    private bool _ipsecUsesCertificate;

    public bool IpsecUsesPsk
    {
        get => !IpsecUsesCertificate;
        set => IpsecUsesCertificate = !value;
    }

    public bool ShowPppOptions => VpnConfigParser.UsesPpp(Protocol);

    [RelayCommand]
    private void SetIpsecMode(string? mode) => IpsecUsesCertificate = mode == "cert";

    /// <summary>Windows fixes the port of L2TP, IKEv2 and PPTP; only SSTP's can move.</summary>
    public bool ShowPort => !VpnConfigParser.IsWindowsVpn(Protocol) || Protocol == ProtocolType.SSTP;
    public int AddressSpan => ShowPort ? 1 : 3;
    public bool ShowIpsec => Protocol == ProtocolType.L2TP;

    public string PppNote => PppAuth is "PAP" or "CHAP" && EncryptionLevel != "Optional"
        ? "PAP and CHAP can't carry PPP encryption, so Neoray uses Optional for them" + (Protocol == ProtocolType.L2TP ? " (IPsec still encrypts everything)." : ".")
        : Protocol == ProtocolType.L2TP
            ? "IPsec encrypts the whole L2TP tunnel; PPP encryption on top is optional."
            : "";

    /// <summary>Windows setting for L2TP servers behind NAT (error 809 without it).</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(NatTraversalText))] private bool _natTraversalEnabled = Neoray.Engine.Carriers.L2tpNatTraversal.IsEnabled();

    public string NatTraversalText => NatTraversalEnabled
        ? "On: Windows can reach L2TP servers behind NAT."
        : "Most L2TP servers sit behind NAT. If connecting ends in error 809, allow NAT-T (a Windows setting).";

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
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsReality), nameof(ShowTlsFields), nameof(ShowInsecure))] private string _security;
    [ObservableProperty] private string _sni;
    [ObservableProperty] private string _fp;
    [ObservableProperty] private string _alpn;
    [ObservableProperty] private string _publicKey;
    [ObservableProperty] private string _shortId;
    [ObservableProperty] private string _spiderX;
    [ObservableProperty] private string _path;
    [ObservableProperty] private string _host;
    /// <summary>Connect without checking the server's certificate (self-signed, or for another name).</summary>
    [ObservableProperty] private bool _allowInsecure;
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
    public bool ShowPsk => Protocol == ProtocolType.L2TP && IpsecUsesPsk;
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
    /// <summary>REALITY has no certificate to check.</summary>
    public bool ShowInsecure => ShowTlsFields && !IsReality;
    public bool IsReality => ShowTransport && Security == "reality";
    public bool IsGrpc => string.Equals(Network, "grpc", StringComparison.OrdinalIgnoreCase);
    public bool ShowHost => !IsGrpc;
    public string PathLabel => IsGrpc ? "Service name" : "Path";
    public bool IsLimited => !IsFullEdit;

    /// <summary>The Windows VPN options (IPsec key, PPP method, encryption) written into the profile's extras.</summary>
    private string? WithWindowsVpnOptions(string? extraJson)
    {
        var o = (string.IsNullOrWhiteSpace(extraJson) ? null : System.Text.Json.Nodes.JsonNode.Parse(extraJson) as System.Text.Json.Nodes.JsonObject)
                ?? new System.Text.Json.Nodes.JsonObject();
        var psk = ShowPsk && !string.IsNullOrWhiteSpace(Psk) ? Psk.Trim() : null;
        Set(VpnConfigParser.PskKey, psk);
        var auth = PppAuthValue(PppAuth);
        Set(VpnConfigParser.AuthKey, ShowPppOptions && auth != VpnConfigParser.PppAuthMethods[0] ? auth : null);
        var enc = EncryptionValue(EncryptionLevel);
        Set(VpnConfigParser.EncryptionKey, ShowPppOptions && enc != VpnConfigParser.DefaultEncryption(Protocol) ? enc : null);
        return o.Count == 0 ? null : o.ToJsonString();

        void Set(string key, string? value)
        {
            if (value is null) o.Remove(key);
            else o[key] = value;
        }
    }

    public ProxyProfile ToProfile()
    {
        static string? N(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        var p = Source;
        var copy = new ProxyProfile
        {
            Id = p.Id,
            Type = Protocol,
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
            ExtraJson = VpnConfigParser.IsWindowsVpn(Protocol) ? WithWindowsVpnOptions(p.ExtraJson) : p.ExtraJson,
            RawShareLink = p.RawShareLink,
            GroupId = p.GroupId,
            LatencyMs = p.LatencyMs,
            Country = p.Country,
        };
        if (ShowInsecure)
            ExtraJson.SetInsecure(copy, AllowInsecure);
        return copy;
    }
}

/// <summary>Editable subscription / group.</summary>
public sealed partial class GroupEditor(GroupEntity group) : ObservableObject
{
    public GroupEntity Source { get; } = group;
    public bool IsSubscription => Source.Type == GroupType.Subscription;
    // "Local" and "Locked" are the app's own names, shown in its language; saved as they are unless renamed.
    private readonly string _shownName = MainViewModel.GroupDisplayName(group.Name);
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NameFlow))]
    private string _name = MainViewModel.GroupDisplayName(group.Name);

    /// <summary>A Persian name is typed right to left whatever the app's language; the other way round it falls apart.</summary>
    public Avalonia.Media.FlowDirection NameFlow => Name.Any(c => c is >= '\u0590' and <= '\u08FF')
        ? Avalonia.Media.FlowDirection.RightToLeft : Avalonia.Media.FlowDirection.LeftToRight;
    public string NameToSave => Name.Trim() == _shownName ? Source.Name : Name.Trim();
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

    /// <summary>Remove was picked straight from a menu: "Keep it" then closes the sheet instead of opening the editor.</summary>
    public bool OpenedOnDelete { get; init; }

    public string DeleteQuestion => Loc.F("Remove “{0}”?", _shownName);

    public string DeleteWarning =>
        (ServerCount switch
        {
            0 => Loc.T("It has no servers in it."),
            1 => Loc.T("The 1 server in it is deleted from Neoray too."),
            _ => Loc.F("The {0} servers in it are deleted from Neoray too.", ServerCount),
        })
        + " " + Loc.T(IsSubscription ? "It also stops updating. You can add the same link again later." : "This can't be undone.");

    public string DeleteButtonText => Loc.T(IsSubscription ? "Remove subscription" : "Remove group");
}

/// <summary>
/// v2rayN-style server and subscription actions: edit, share (QR + link), copy, duplicate.
/// </summary>
public partial class MainViewModel
{
    /// <summary>Set by the window: writes text to the system clipboard.</summary>
    public Func<string, Task>? WriteClipboard { get; set; }

    /// <summary>Reading direction of the app's language, for sentences inside boxes that stay left to right.</summary>
    public Avalonia.Media.FlowDirection TextFlow => Neoray.App.Services.Loc.IsRtl ? Avalonia.Media.FlowDirection.RightToLeft : Avalonia.Media.FlowDirection.LeftToRight;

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

    private string _shareLinkText = "", _shareLinkHint = "";
    private string? _shareJson;

    /// <summary>The sheet shows the JSON config instead of the link.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShareLink))]
    private bool _isShareJson;

    public bool IsShareLink => !IsShareJson;
    public bool ShareHasJson => _shareJson is not null;

    /// <summary>Set by the window: saves text where the user picks; returns the file's name.</summary>
    public Func<string, string, Task<string?>>? SaveTextFile { get; set; }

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

    /// <summary>Add servers → Enter details: an empty L2TP/IPsec (or IKEv2, SSTP, PPTP) server to fill in.</summary>
    [RelayCommand]
    private void NewServer(string? type)
    {
        var protocol = Enum.TryParse<ProtocolType>(type, out var t) && ServerEditor.NewProtocols.Contains(t) ? t : ProtocolType.L2TP;
        var blank = new ProxyProfile { Type = protocol, Port = VpnConfigParser.DefaultPort(protocol) };
        Editor = new ServerEditor(blank, "", isNew: true);
        IsAddSheetOpen = false;
        IsEditSheetOpen = true;
    }

    /// <summary>Lets Windows reach L2TP/IPsec servers behind NAT (fixes error 809).</summary>
    [RelayCommand]
    private async Task AllowL2tpNatTraversalAsync()
    {
        try
        {
            var applied = await Neoray.Engine.Carriers.L2tpNatTraversal.EnableAsync();
            if (Editor is { } ed) ed.NatTraversalEnabled = Neoray.Engine.Carriers.L2tpNatTraversal.IsEnabled();
            Toast("NAT-T allowed", applied
                ? "Windows can now reach L2TP servers behind NAT."
                : "Restart Windows once for it to take effect.");
        }
        catch (Exception ex)
        {
            if (Editor is { } ed) ed.Error = ex.Message;
            FileLog.Write("nat-t", ex.ToString());
        }
    }

    [RelayCommand]
    private async Task SaveProfileEditAsync()
    {
        var ed = Editor;
        if (ed is null) return;
        ed.Error = "";
        if (string.IsNullOrWhiteSpace(ed.Address) || ed.Port is < 1 or > 65535)
        {
            ed.Error = ed.IsNew ? "Enter the server address." : "Enter an address and a port between 1 and 65535.";
            return;
        }
        if (VpnConfigParser.IsWindowsVpn(ed.Protocol) && string.IsNullOrWhiteSpace(ed.Username))
        {
            ed.Error = $"{ed.ProtocolName} needs the username and password your provider gave you.";
            return;
        }
        if (ed.ShowPsk && string.IsNullOrWhiteSpace(ed.Psk))
        {
            ed.Error = "Enter the IPsec pre-shared key (also called secret or PSK), or choose Certificate if the server has none.";
            return;
        }

        if (ed.IsNew)
        {
            await AddTypedServerAsync(ed);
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
            // Changed by hand here, now or before: the next subscription refresh keeps it that way.
            if (ed.ShowInsecure && (ed.AllowInsecure != ExtraJson.IsInsecure(ed.Source) || ExtraJson.Get(ed.Source, ExtraJson.UserInsecureKey) is not null))
                ExtraJson.Set(final, ExtraJson.UserInsecureKey, ed.AllowInsecure ? "1" : "0");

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

    private async Task AddTypedServerAsync(ServerEditor ed)
    {
        try
        {
            var profile = ed.ToProfile();
            if (string.IsNullOrWhiteSpace(profile.Name))
                profile.Name = profile.Address;
            var link = ShareLinkWriter.Write(profile)
                       ?? throw new InvalidOperationException("This server type can't be saved.");
            var added = await _engine.ImportAsync(link);
            if (added.Count == 0)
            {
                ed.Error = "Neoray couldn't read these details. Check the address.";
                return;
            }
            IsEditSheetOpen = false;
            await RefreshListsAsync();
            await ViewProfile(added[0].Id);
            SelectedTab = AppTab.Servers;
            Toast("Server added", profile.Name);
        }
        catch (Exception ex)
        {
            ed.Error = ex.Message;
            FileLog.Write("new-server", ex.ToString());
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
        OpenShare(p!.Name, link, "Scan with v2rayNG, Hiddify, Streisand or Neoray on another device.", await JsonOfAsync([p]));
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

    /// <summary>The app's own group names follow the language; the user's stay as typed.</summary>
    internal static string GroupDisplayName(string name) => name.Trim() is "Local" or "Locked" ? Loc.T(name.Trim()) : name;

    public bool IsSubscriptionGroup(string groupId) =>
        Groups.Any(g => g.Id == groupId && g.Type == nameof(GroupType.Subscription));

    /// <summary>Right-click "Remove": opens the group sheet straight on the confirm step.</summary>
    [RelayCommand]
    private async Task RemoveGroupAsync(string? groupId)
    {
        var g = string.IsNullOrEmpty(groupId) ? null : await _engine.Database.GetGroupAsync(groupId);
        if (g is null) return;
        GroupEditor = new GroupEditor(g) { ServerCount = Profiles.Count(p => p.GroupId == g.Id), OpenedOnDelete = true, ConfirmingDelete = true };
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
        if (GroupEditor is not { } ed)
            return;
        if (ed.OpenedOnDelete)
            IsGroupSheetOpen = false;
        else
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
                ed.ServerCount == 1 ? Loc.F("“{0}” and its 1 server are gone.", GroupDisplayName(g.Name))
                : Loc.F("“{0}” and its {1} servers are gone.", GroupDisplayName(g.Name), ed.ServerCount));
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
        g.Name = ed.NameToSave;
        if (ed.IsSubscription) g.Url = ed.Url.Trim();
        g.AutoUpdateMinutes = (int)Math.Clamp(ed.AutoUpdateMinutes, 0, 10080);
        await _engine.Database.UpsertGroupAsync(g);
        _engine.Subscriptions.Reschedule(g);
        IsGroupSheetOpen = false;
        await RefreshListsAsync();
        Toast(ed.IsSubscription ? "Subscription saved" : "Group saved",
            urlChanged ? "Press Update to fetch servers from the new URL." : GroupDisplayName(g.Name));
    }

    [RelayCommand]
    private async Task ShareGroupAsync(string? groupId)
    {
        if (GuardProtectedGroup(groupId)) return;
        var g = string.IsNullOrEmpty(groupId) ? null : await _engine.Database.GetGroupAsync(groupId);
        if (g?.Type == GroupType.Subscription && !string.IsNullOrWhiteSpace(g.Url))
        {
            OpenShare(g.Name, g.Url!, "Subscription URL. Anyone with it gets every server and future updates.", await JsonOfAsync(await GroupProxiesAsync(groupId)));
            return;
        }
        var links = await GroupLinksAsync(groupId);
        if (links.Count == 0)
        {
            Toast("Nothing to share", "This group has no servers with a share link.");
            return;
        }
        OpenShare(g?.Name ?? "All servers", string.Join('\n', links),
            links.Count == 1 ? "1 server." : $"{links.Count} servers, one link per line.", await JsonOfAsync(await GroupProxiesAsync(groupId)));
    }

    [RelayCommand]
    private async Task CopyGroupLinksAsync(string? groupId)
    {
        if (GuardProtectedGroup(groupId)) return;
        var links = await GroupLinksAsync(groupId);
        if (links.Count == 0) return;
        await CopyAsync(string.Join('\n', links), "Links copied", links.Count == 1 ? "1 server" : $"{links.Count} servers");
    }

    private async Task<List<string>> GroupLinksAsync(string? groupId) =>
        (await GroupProxiesAsync(groupId)).Select(ShareLinkWriter.ShareLink).OfType<string>().ToList();

    private async Task<List<ProxyProfile>> GroupProxiesAsync(string? groupId)
    {
        var all = await _engine.Database.ListProfilesAsync();
        return all.Where(e => (string.IsNullOrEmpty(groupId) || groupId == "__all__" || e.GroupId == groupId) && !IsProtectedGroup(e.GroupId))
            .Select(ProfileMapper.ToProxyProfile)
            .ToList();
    }

    /// <summary>The servers as a JSON config other apps can run; null when none of them has that form.</summary>
    private static async Task<string?> JsonOfAsync(IReadOnlyList<ProxyProfile> profiles)
    {
        // One server that skips the certificate check on Xray: its certificate goes into the config,
        // the only form Xray takes. For a whole group that would mean calling every server.
        if (profiles.Count == 1 && CoreSelector.RequiresXray(profiles[0]))
            await InsecureCertPin.ApplyAsync(profiles[0]);
        return await Task.Run(() => ConfigExport.Write(profiles));
    }

    [RelayCommand]
    private async Task CopyProfileJsonAsync(string? id)
    {
        if (await GuardProtectedProfileAsync(id)) return;
        var p = await LoadProxyAsync(id);
        if (p is null) return;
        if (await JsonOfAsync([p]) is not { } json)
        {
            Toast("No JSON for this server", "OpenVPN and the Windows VPNs have no JSON form.");
            return;
        }
        await CopyAsync(json, "JSON config copied", p.Name);
    }

    // ── share sheet ────────────────────────────────────────────────────────

    [RelayCommand]
    private async Task CopyShareTextAsync() => await CopyAsync(ShareValue, "Copied", ShareTitle);

    private string ShareValue => IsShareJson ? _shareJson ?? "" : _shareLinkText;

    [RelayCommand]
    private void ShowShareFormat(string format)
    {
        IsShareJson = format == "json" && ShareHasJson;
        var text = ShareValue;
        // A whole subscription can be megabytes; the box only previews it, Copy and Save take all of it.
        ShareText = text.Length > 4000 ? text[..4000] + "\n…" : text;
        ShareHint = IsShareJson
            ? "The complete config for v2rayN, v2rayNG, Xray or sing-box, with your settings left out."
            : _shareLinkHint;
        ShareQr = IsShareJson ? null : MakeQr(text);
        ShareHasQr = ShareQr is not null;
        if (IsShareLink && !ShareHasQr)
            ShareHint = "Too long for a QR code; copy the text instead.";
    }

    [RelayCommand]
    private async Task SaveShareFileAsync()
    {
        if (SaveTextFile is null) return;
        try
        {
            var name = string.Concat(ProfileRow.StripFlags(ShareTitle).Split(Path.GetInvalidFileNameChars())).Trim();
            if (await SaveTextFile((name.Length == 0 ? "neoray" : name) + (IsShareJson ? ".json" : ".txt"), ShareValue) is { } saved)
                Toast("File saved", saved);
        }
        catch (Exception ex)
        {
            Toast("Couldn't save the file", ex.Message);
        }
    }

    private void OpenShare(string title, string text, string hint, string? json = null)
    {
        ShareTitle = title;
        (_shareLinkText, _shareLinkHint, _shareJson) = (text, hint, json);
        OnPropertyChanged(nameof(ShareHasJson));
        ShowShareFormat("link");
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
