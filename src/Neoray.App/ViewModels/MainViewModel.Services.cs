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

    public string ServiceCodeTitle => DefaultService is { } s ? $"Have a {s.Name} code?" : "";

    public string ServiceCodeHint => DefaultService is { } s
        ? $"Enter the code {s.Name} gave you. Your servers are added and kept up to date; nothing else to type."
        : "";

    // ── Lock & share sheet ─────────────────────────────────────────────
    [ObservableProperty] private bool _isLockSheetOpen;
    [ObservableProperty] private string _lockShareName = "";
    [ObservableProperty] private string _lockSharePassword = "";
    [ObservableProperty] private string _lockShareExpiry = "30 days";
    private string? _lockProfileId;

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
                ? exp <= DateTimeOffset.UtcNow ? "Locked · expired" : $"Locked · until {exp.ToLocalTime():d MMM yyyy}"
                : "Locked";
        }
        var name = _engine.Services.Providers.FirstOrDefault(p => p.Id == provider)?.Name ?? provider;
        return $"Protected by {name}";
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
            Toast($"{code.Provider.Name} added", added > 0
                ? $"{added} server{(added == 1 ? "" : "s")} ready. Updates on its own."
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
        var until = result.Payload!.ExpiresUtc is { } e ? $"Works until {e.ToLocalTime():d MMM yyyy}." : "It doesn't expire.";
        Toast("Locked config added", $"{group.Name} is ready. {until}");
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
        LockShareName = ProfileRow.StripFlags(entity.Name);
        LockSharePassword = "";
        LockShareExpiry = "30 days";
        IsLockSheetOpen = true;
    }

    [RelayCommand]
    private void CloseLockSheet() => IsLockSheetOpen = false;

    [RelayCommand]
    private async Task CreateLockAsync()
    {
        var proxy = await LoadProxyAsync(_lockProfileId);
        var link = proxy is null ? null : ShareLinkWriter.ShareLink(proxy);
        if (string.IsNullOrEmpty(link))
        {
            Toast("Can't lock this server", "It has no share link to lock.");
            return;
        }

        DateTimeOffset? expires = LockShareExpiry switch
        {
            "1 day" => DateTimeOffset.UtcNow.AddDays(1),
            "7 days" => DateTimeOffset.UtcNow.AddDays(7),
            "30 days" => DateTimeOffset.UtcNow.AddDays(30),
            "90 days" => DateTimeOffset.UtcNow.AddDays(90),
            "1 year" => DateTimeOffset.UtcNow.AddYears(1),
            _ => null,
        };
        var payload = new LockedPayload
        {
            ShareLink = link,
            Name = string.IsNullOrWhiteSpace(LockShareName) ? proxy!.Name : LockShareName.Trim(),
            ExpiresUtc = expires,
        };
        var password = LockSharePassword;
        var locked = await Task.Run(() => LockedConfig.Seal(payload, password));

        IsLockSheetOpen = false;
        var hint = (string.IsNullOrEmpty(password)
                       ? "Only Neoray can open it. Add a password next time for real protection."
                       : "Only Neoray can open it, with the password. Send the password separately.")
                   + (expires is { } x ? $" Stops working on {x.ToLocalTime():d MMM yyyy}." : "");
        OpenShare(payload.Name!, locked, hint);
    }
}

public partial class ProfileRow
{
    /// <summary>From a service code or a locked config: details hidden, nothing shareable.</summary>
    public bool IsProtected { get; init; }

    public bool CanShare => !IsProtected;
}

public partial class GroupTab
{
    public bool IsProtected { get; init; }

    public bool CanShare => !IsProtected;
}
