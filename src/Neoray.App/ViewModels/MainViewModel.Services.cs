using Neoray.App.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Neoray.Engine;
using Neoray.Engine.Branding;
using Neoray.Engine.Locking;
using Neoray.Protocols.Parsing;

namespace Neoray.App.ViewModels;

/// <summary>
/// Protected servers: a VPN service added with one code (HMRay), and locked configs
/// (<c>neoray://lock/…</c>). Both connect normally, but their addresses are never shown and
/// they cannot be shared, copied or edited. Also "Lock &amp; share" for your own servers.
/// </summary>
public partial class MainViewModel
{
    /// <summary>Group id → service id ("hmray", or "lock:&lt;expiry&gt;").</summary>
    private IReadOnlyDictionary<string, string> _serviceGroups = new Dictionary<string, string>();

    // ── Opening a locked link (Add sheet) ──────────────────────────────
    [ObservableProperty] private string _lockPassword = "";

    public bool ImportIsLocked => LockedConfig.IsLockedLink(ImportText);

    public bool ImportNeedsPassword => ImportIsLocked && LockedConfig.PeekHeader(ImportText.Trim())?.NeedsPassword == true;

    // ── Service code ───────────────────────────────────────────────────
    [ObservableProperty] private string _serviceCodeText = "";

    public ServiceProvider? DefaultService => _engine.Services.Default;

    public bool HasServiceCodeEntry => DefaultService is not null;

    public string ServiceCodeTitle => DefaultService is { } s ? Loc.F("Have a {0} code?", s.Name) : "";

    public string ServiceCodeHint => DefaultService is { } s
        ? Loc.F("Enter the code {0} gave you. Your servers are added and kept up to date; nothing else to type.", s.Name)
        : "";

    // ── Lock & share sheet ─────────────────────────────────────────────
    [ObservableProperty] private bool _isLockSheetOpen;
    [ObservableProperty] private string _lockShareName = "";
    [ObservableProperty] private string _lockSharePassword = "";
    [ObservableProperty] private string _lockShareExpiry = "30 days";
    [ObservableProperty] private bool _lockWholeGroup;
    [ObservableProperty] private int _lockGroupCount;
    [ObservableProperty] private string _lockGroupLabel = "";
    private string? _lockProfileId;
    private string? _lockGroupId;
    private string _lockServerName = "";
    private string _lockGroupName = "";

    /// <summary>Set by the window: asks where to save a file (suggested name, bytes); returns its name, or null if cancelled.</summary>
    public Func<string, byte[], Task<string?>>? SaveLockedFile { get; set; }

    public bool CanLockWholeGroup => LockGroupCount > 1;

    partial void OnLockGroupCountChanged(int value) => OnPropertyChanged(nameof(CanLockWholeGroup));

    partial void OnLockWholeGroupChanged(bool value) => LockShareName = value ? _lockGroupName : _lockServerName;

    public IReadOnlyList<string> LockExpiryOptions { get; } = new[] { "1 day", "7 days", "30 days", "90 days", "1 year", "Never" };

    public bool LockShareHasPassword => !string.IsNullOrEmpty(LockSharePassword);

    partial void OnLockSharePasswordChanged(string value) => OnPropertyChanged(nameof(LockShareHasPassword));

    private bool IsProtectedGroup(string? groupId) => groupId is not null && _serviceGroups.ContainsKey(groupId);

    private string ProtectedLabel(string groupId)
    {
        if (!_serviceGroups.TryGetValue(groupId, out var provider)) return "";
        if (LockPolicy.IsLock(provider))
        {
            return LockPolicy.ExpiryOf(provider) is { } exp
                ? exp <= DateTimeOffset.UtcNow ? Loc.T("Locked · expired") : Loc.F("Locked · until {0}", exp.ToLocalTime().ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture))
                : Loc.T("Locked");
        }
        var name = _engine.Services.Providers.FirstOrDefault(p => p.Id == provider)?.Name ?? provider;
        return Loc.F("Protected by {0}", name);
    }

    private async Task<bool> GuardProtectedProfileAsync(string? id)
    {
        if (string.IsNullOrEmpty(id)) return false;
        var entity = await _engine.Database.GetProfileAsync(id);
        if (entity is null || !IsProtectedGroup(entity.GroupId)) return false;
        Toast("This server is protected", "Its details stay hidden, so it can't be shared, copied or edited.");
        return true;
    }

    private bool GuardProtectedGroup(string? groupId)
    {
        if (!IsProtectedGroup(groupId)) return false;
        Toast("This subscription is protected", "Its servers stay hidden, so they can't be shared or copied.");
        return true;
    }

    /// <summary>
    /// Service codes and locked links. Null when <paramref name="text"/> is neither, so the
    /// normal import runs.
    /// </summary>
    private async Task<bool?> TryImportProtectedAsync(string text, bool allowBareCode = false)
    {
        if (LockedConfig.IsLockedLink(text))
            return await ImportLockedAsync(text.Trim());

        if (_engine.Services.TryParse(text, out var code, allowBareCode))
        {
            var before = Profiles.Count;
            var group = await _engine.ImportServiceCodeAsync(code);
            await RefreshListsAsync();
            var added = Math.Max(0, Profiles.Count - before);
            Toast(Loc.F("{0} added", code.Provider.Name), added > 0
                ? Loc.F("{0} servers ready. Updates on its own.", added)
                : "Your service was saved. It has no servers right now; it updates on its own.");
            OpenGroupInServers(group.Id);
            await SelectFirstIfNoneAsync();
            return true;
        }
        return null;
    }

    private async Task<bool> ImportLockedAsync(string link)
    {
        var header = LockedConfig.PeekHeader(link);
        if (header is null)
        {
            Toast("Can't open this locked config", "The link is damaged or from a newer Neoray. Ask for it again.");
            return false;
        }
        if (header.NeedsPassword && string.IsNullOrEmpty(LockPassword))
        {
            ImportText = link;
            IsAddSheetOpen = true;
            Toast("Password needed", "This config is locked. Enter the password you were given.");
            return false;
        }

        var now = DateTimeOffset.UtcNow;
        if (LockPolicy.Clock(_engine.Paths) is { } clock && !clock.Check(now))
        {
            Toast("Check your clock", "This PC's clock was turned back. Set the correct time, then try again.");
            return false;
        }

        // PBKDF2 with many rounds takes a moment; keep the window responsive.
        var password = LockPassword;
        var result = await Task.Run(() => LockedConfig.Open(link, password, now));
        switch (result.Error)
        {
            case LockError.None:
                break;
            case LockError.WrongPasswordOrTampered:
                Toast("Wrong password", "Check the password and try again.");
                return false;
            case LockError.Expired:
                Toast("This config has expired", "Ask whoever shared it for a new one.");
                return false;
            case LockError.UnsupportedVersion:
                Toast("Update Neoray", "This locked config needs a newer version.");
                return false;
            default:
                Toast("Can't open this locked config", "The link is damaged. Ask for it again.");
                return false;
        }

        var group = await _engine.ImportLockedAsync(result.Payload!);
        LockPassword = "";
        await RefreshListsAsync();
        var until = result.Payload!.ExpiresUtc is { } e ? Loc.F("Works until {0}.", e.ToLocalTime().ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture)) : "It doesn't expire.";
        Toast("Locked config added", Loc.F("{0} is ready.", GroupDisplayName(group.Name)) + " " + Loc.Message(until));
        await SelectFirstIfNoneAsync();
        return true;
    }

    [RelayCommand]
    private async Task AddServiceCodeAsync()
    {
        var code = ServiceCodeText.Trim();
        if (code.Length == 0 || IsImporting) return;
        IsImporting = true;
        try
        {
            if (await TryImportProtectedAsync(code, allowBareCode: true) is true)
            {
                ServiceCodeText = "";
                IsAddSheetOpen = false;
            }
            else
            {
                Toast("That code doesn't look right", "Codes are letters and numbers, as your provider sent them.");
            }
        }
        catch (Exception ex)
        {
            Toast("Couldn't add the service", ex.Message);
        }
        finally
        {
            IsImporting = false;
        }
    }

    // ── Lock & share ──────────────────────────────────────────────────

    [RelayCommand]
    private async Task OpenLockSheetAsync(string? id)
    {
        if (string.IsNullOrEmpty(id) || await GuardProtectedProfileAsync(id)) return;
        var entity = await _engine.Database.GetProfileAsync(id);
        if (entity is null) return;
        _lockProfileId = id;
        _lockGroupId = entity.GroupId;
        _lockServerName = ProfileRow.StripFlags(entity.Name);
        var group = string.IsNullOrEmpty(entity.GroupId) ? null : await _engine.Database.GetGroupAsync(entity.GroupId);
        _lockGroupName = group?.Name ?? "My servers";
        LockGroupCount = string.IsNullOrEmpty(entity.GroupId) ? 0 : (await GroupLockItemsAsync(entity.GroupId)).Count;
        LockGroupLabel = Loc.F("Lock all {0} servers of {1} in one file", LockGroupCount, _lockGroupName);
        LockWholeGroup = false;
        LockShareName = _lockServerName;
        LockSharePassword = "";
        LockShareExpiry = "30 days";
        IsLockSheetOpen = true;
    }

    [RelayCommand]
    private void CloseLockSheet() => IsLockSheetOpen = false;

    /// <summary>Name + share link of every lockable server in a group, in list order.</summary>
    private async Task<List<(string Name, string Link)>> GroupLockItemsAsync(string groupId)
    {
        var all = await _engine.Database.ListProfilesAsync();
        return all.Where(e => e.GroupId == groupId && !IsProtectedGroup(e.GroupId))
            .Select(e => (Name: ProfileRow.StripFlags(e.Name), Link: ShareLinkWriter.ShareLink(ProfileMapper.ToProxyProfile(e))))
            .Where(x => !string.IsNullOrWhiteSpace(x.Link))
            .Select(x => (x.Name, x.Link!))
            .ToList();
    }

    /// <summary>The lock the sheet describes: one server, or the whole group. Null (with a toast) when there's nothing to lock.</summary>
    private async Task<LockedPayload?> BuildLockPayloadAsync()
    {
        DateTimeOffset? expires = LockShareExpiry switch
        {
            "1 day" => DateTimeOffset.UtcNow.AddDays(1),
            "7 days" => DateTimeOffset.UtcNow.AddDays(7),
            "30 days" => DateTimeOffset.UtcNow.AddDays(30),
            "90 days" => DateTimeOffset.UtcNow.AddDays(90),
            "1 year" => DateTimeOffset.UtcNow.AddYears(1),
            _ => null,
        };

        if (LockWholeGroup && !string.IsNullOrEmpty(_lockGroupId))
        {
            var items = await GroupLockItemsAsync(_lockGroupId);
            if (items.Count == 0)
            {
                Toast("Nothing to lock", "This group has no servers with a share link.");
                return null;
            }
            return new LockedPayload
            {
                ShareLink = string.Join('\n', items.Select(i => i.Link)),
                Name = string.IsNullOrWhiteSpace(LockShareName) ? _lockGroupName : LockShareName.Trim(),
                Names = items.Select(i => string.IsNullOrWhiteSpace(i.Name) ? "Server" : i.Name).ToList(),
                ExpiresUtc = expires,
            };
        }

        var proxy = await LoadProxyAsync(_lockProfileId);
        var link = proxy is null ? null : ShareLinkWriter.ShareLink(proxy);
        if (string.IsNullOrEmpty(link))
        {
            Toast("Can't lock this server", "It has no share link to lock.");
            return null;
        }
        return new LockedPayload
        {
            ShareLink = link,
            Name = string.IsNullOrWhiteSpace(LockShareName) ? ProfileRow.StripFlags(proxy!.Name) : LockShareName.Trim(),
            ExpiresUtc = expires,
        };
    }

    private string LockHint(LockedPayload payload, string? password, string what) =>
        (string.IsNullOrEmpty(password)
            ? Loc.F("Only Neoray can open this {0}. Add a password next time for real protection.", Loc.T(what))
            : Loc.F("Only Neoray can open this {0}, with the password. Send the password separately.", Loc.T(what)))
        + (payload.ExpiresUtc is { } x ? " " + Loc.F("Stops working on {0}.", x.ToLocalTime().ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture)) : "");

    /// <summary>Lock &amp; share as a <c>.neoray</c> file: the main way to hand out a locked config.</summary>
    [RelayCommand]
    private async Task SaveLockFileAsync()
    {
        var payload = await BuildLockPayloadAsync();
        if (payload is null) return;
        if (SaveLockedFile is null)
        {
            Toast("Can't save files here", "Use \"Copy as link\" instead.");
            return;
        }
        var password = LockSharePassword;
        byte[] bytes;
        try
        {
            var locked = await Task.Run(() => LockedConfig.Seal(payload, password));
            bytes = LockedFile.ToFileBytes(locked);
        }
        catch (Exception ex)
        {
            Toast("Couldn't lock it", ex.Message);
            return;
        }

        string? saved;
        try
        {
            saved = await SaveLockedFile(LockedFile.FileNameFor(payload.Name), bytes);
        }
        catch (Exception ex)
        {
            Toast("Couldn't save the file", ex.Message);
            return;
        }
        if (saved is null) return; // picker cancelled: keep the sheet as it is

        IsLockSheetOpen = false;
        var count = payload.Names?.Count ?? 1;
        Toast("Locked file saved", $"{saved}{(count > 1 ? $" · {count} servers" : "")}. {LockHint(payload, password, "file")}");
    }

    /// <summary>The same lock as a <c>neoray://lock/</c> link, for chats that don't take files.</summary>
    [RelayCommand]
    private async Task CreateLockAsync()
    {
        var payload = await BuildLockPayloadAsync();
        if (payload is null) return;
        var password = LockSharePassword;
        var locked = await Task.Run(() => LockedConfig.Seal(payload, password));
        IsLockSheetOpen = false;
        OpenShare(payload.Name!, locked, LockHint(payload, password, "link"));
    }
}

public partial class ProfileRow
{
    /// <summary>From a service code or a locked config: details hidden, nothing shareable.</summary>
    public bool IsProtected { get; init; }

    public bool CanShare => !IsProtected;

    /// <summary>Address and port may be shown: not locked, and the config has them.</summary>
    public bool HasAddress => !IsProtected && Address.Length > 0 && Port > 0;
}

public partial class GroupTab
{
    public bool IsProtected { get; init; }

    public bool CanShare => !IsProtected;
}
