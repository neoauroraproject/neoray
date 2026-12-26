using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Neoray.Engine.Safeguard;

/// <summary>
/// Makes Windows agree with the tunnel's exit location: time zone, home region (GeoName),
/// and Location Services. Every original value goes into the <see cref="SafeguardJournal"/>
/// first, and <see cref="Restore"/> puts it back.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class SystemGeoSync
{
    private const string TzAutoUpdateKey = @"SYSTEM\CurrentControlSet\Services\tzautoupdate";
    private const string LocationConsentKey =
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\location";

    private readonly SafeguardJournal _journal;

    public SystemGeoSync(SafeguardJournal journal) => _journal = journal;

    public static string CurrentTimeZoneId
    {
        get
        {
            TimeZoneInfo.ClearCachedData();
            return TimeZoneInfo.Local.Id;
        }
    }

    /// <summary>Maps an IANA zone (e.g. "Europe/Berlin") to a Windows zone id.</summary>
    public static string? ToWindowsTimeZone(string? iana)
    {
        if (string.IsNullOrWhiteSpace(iana))
            return null;
        if (TimeZoneInfo.TryConvertIanaIdToWindowsId(iana.Trim(), out var win))
            return win;

        try
        {
            // Already a Windows id, or resolvable by the system.
            return TimeZoneInfo.FindSystemTimeZoneById(iana.Trim()).Id;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Sets the system time zone. Returns the Windows id now in effect, or null if unchanged/failed.
    /// Automatic time zone is turned off first, or Windows would switch it straight back.
    /// </summary>
    public string? ApplyTimeZone(string? iana)
    {
        var target = ToWindowsTimeZone(iana);
        if (target is null)
            return null;

        var current = CurrentTimeZoneId;
        var alreadySet = string.Equals(current, target, StringComparison.OrdinalIgnoreCase);
        if (alreadySet && (ReadTzAutoUpdateStart() is null or 4))
            return target;

        _journal.Update(j =>
        {
            j.OriginalTimeZoneId ??= current;
            j.OriginalTzAutoUpdateStart ??= ReadTzAutoUpdateStart() ?? 3;
        });

        SetTzAutoUpdateStart(4);
        RunQuiet("sc.exe", "stop tzautoupdate");
        if (alreadySet)
            return target;

        if (!RunQuiet("tzutil.exe", $"/s \"{target}\""))
            return null;

        return string.Equals(CurrentTimeZoneId, target, StringComparison.OrdinalIgnoreCase) ? target : null;
    }

    /// <summary>Sets the Windows home region (Settings → Region) to an ISO country code.</summary>
    public bool ApplyRegion(string? countryCode)
    {
        if (string.IsNullOrWhiteSpace(countryCode) || countryCode.Length != 2)
            return false;

        var current = GetGeoName();
        if (string.Equals(current, countryCode, StringComparison.OrdinalIgnoreCase))
            return true;

        _journal.Update(j => j.OriginalGeoName ??= current ?? "");
        return SetUserGeoName(countryCode.ToUpperInvariant());
    }

    /// <summary>Denies Windows Location Services to every app (the system-wide switch).</summary>
    public bool BlockLocation()
    {
        try
        {
            using var key = Registry.LocalMachine.CreateSubKey(LocationConsentKey, writable: true);
            var current = key.GetValue("Value") as string ?? "";
            if (current.Equals("Deny", StringComparison.OrdinalIgnoreCase))
                return true;

            _journal.Update(j => j.OriginalLocationConsent ??= current);
            key.SetValue("Value", "Deny", RegistryValueKind.String);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsLocationBlocked()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(LocationConsentKey);
            return (key?.GetValue("Value") as string)?.Equals("Deny", StringComparison.OrdinalIgnoreCase) == true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Puts back every value recorded in the journal, then clears it.</summary>
    public void Restore()
    {
        var j = _journal.Load();
        if (j.IsEmpty)
        {
            _journal.Clear();
            return;
        }

        if (j.OriginalTimeZoneId is { Length: > 0 } tz)
            RunQuiet("tzutil.exe", $"/s \"{tz}\"");

        if (j.OriginalTzAutoUpdateStart is { } start)
            SetTzAutoUpdateStart(start);

        if (j.OriginalGeoName is { Length: 2 } geo)
            SetUserGeoName(geo);

        if (j.OriginalLocationConsent is not null)
        {
            try
            {
                using var key = Registry.LocalMachine.CreateSubKey(LocationConsentKey, writable: true);
                if (j.OriginalLocationConsent.Length == 0)
                    key.DeleteValue("Value", throwOnMissingValue: false);
                else
                    key.SetValue("Value", j.OriginalLocationConsent, RegistryValueKind.String);
            }
            catch
            {
                // ignore: best effort
            }
        }

        TimeZoneInfo.ClearCachedData();
        _journal.Clear();
    }

    public static string? GetGeoName()
    {
        var buffer = new char[16];
        var len = GetUserDefaultGeoName(buffer, buffer.Length);
        return len > 1 ? new string(buffer, 0, len - 1) : null;
    }

    private static int? ReadTzAutoUpdateStart()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(TzAutoUpdateKey);
            return key?.GetValue("Start") as int?;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Goes through the service manager: it keeps its own copy of the start type and ignores a
    /// registry edit until reboot, so a "disabled" service would still be triggered and put the
    /// real time zone back minutes later.
    /// </summary>
    private static void SetTzAutoUpdateStart(int value)
    {
        var mode = value switch { 2 => "auto", 4 => "disabled", _ => "demand" };
        if (RunQuiet("sc.exe", $"config tzautoupdate start= {mode}"))
            return;

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(TzAutoUpdateKey, writable: true);
            key?.SetValue("Start", value, RegistryValueKind.DWord);
        }
        catch
        {
            // Not elevated or key missing (Server SKUs): time zone may still be set below.
        }
    }

    private static bool RunQuiet(string exe, string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                Arguments = args,
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            if (p is null)
                return false;
            p.WaitForExit(8000);
            return p.HasExited && p.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetUserDefaultGeoName([Out] char[] geoName, int geoNameCount);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetUserGeoName(string geoName);
}
