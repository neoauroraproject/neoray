using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Neoray.Engine.Services;

/// <summary>
/// Windows system proxy via HKCU Internet Settings. No-op on non-Windows.
/// </summary>
public sealed class SystemProxyService
{
    private const string InternetSettingsKey = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";

    private bool _applied;
    private int? _previousEnable;
    private string? _previousServer;
    private string? _previousOverride;

    public bool IsSupported => OperatingSystem.IsWindows();

    public bool IsApplied => _applied;

    /// <summary>
    /// Enables system HTTP/HTTPS proxy pointing at the local mixed/http listener.
    /// </summary>
    public void Apply(string host, int port, string? bypass = null)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("System proxy is only supported on Windows.");

        ApplyWindows(host, port, bypass);
    }

    [SupportedOSPlatform("windows")]
    private void ApplyWindows(string host, int port, string? bypass)
    {
        bypass ??= "localhost;127.*;10.*;172.16.*;172.17.*;172.18.*;172.19.*;172.20.*;172.21.*;172.22.*;172.23.*;172.24.*;172.25.*;172.26.*;172.27.*;172.28.*;172.29.*;172.30.*;172.31.*;192.168.*;<local>";

        using var key = Registry.CurrentUser.OpenSubKey(InternetSettingsKey, writable: true)
                        ?? throw new InvalidOperationException("Unable to open Internet Settings registry key.");

        if (!_applied)
        {
            _previousEnable = key.GetValue("ProxyEnable") as int?;
            _previousServer = key.GetValue("ProxyServer") as string;
            _previousOverride = key.GetValue("ProxyOverride") as string;
        }

        var server = $"{host}:{port}";
        key.SetValue("ProxyEnable", 1, RegistryValueKind.DWord);
        key.SetValue("ProxyServer", server, RegistryValueKind.String);
        key.SetValue("ProxyOverride", bypass, RegistryValueKind.String);
        NotifyInternetOptionChanged();
        _applied = true;
    }

    /// <summary>
    /// Clears proxy if we previously applied it (restores prior values).
    /// </summary>
    public bool TryRevert()
    {
        if (!OperatingSystem.IsWindows() || !_applied)
            return false;

        return TryRevertWindows();
    }

    [SupportedOSPlatform("windows")]
    private bool TryRevertWindows()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(InternetSettingsKey, writable: true);
            if (key is null)
                return false;

            if (_previousEnable.HasValue)
                key.SetValue("ProxyEnable", _previousEnable.Value, RegistryValueKind.DWord);
            else
                key.SetValue("ProxyEnable", 0, RegistryValueKind.DWord);

            if (_previousServer is not null)
                key.SetValue("ProxyServer", _previousServer, RegistryValueKind.String);
            else
                key.DeleteValue("ProxyServer", throwOnMissingValue: false);

            if (_previousOverride is not null)
                key.SetValue("ProxyOverride", _previousOverride, RegistryValueKind.String);
            else
                key.DeleteValue("ProxyOverride", throwOnMissingValue: false);

            NotifyInternetOptionChanged();
            _applied = false;
            _previousEnable = null;
            _previousServer = null;
            _previousOverride = null;
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Startup recovery: if the system proxy still points at our local listener (left behind by a
    /// crash), turn it off. Otherwise every browser would fail against a port nobody listens on.
    /// </summary>
    public bool ClearIfStale(string host, int port)
    {
        if (!OperatingSystem.IsWindows() || _applied)
            return false;

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(InternetSettingsKey, writable: false);
            if (key?.GetValue("ProxyEnable") is not int enabled || enabled == 0)
                return false;
            if (!string.Equals(key.GetValue("ProxyServer") as string, $"{host}:{port}", StringComparison.OrdinalIgnoreCase))
                return false;
        }
        catch
        {
            return false;
        }

        ForceDisableWindows();
        return true;
    }

    /// <summary>
    /// Forces ProxyEnable=0 (emergency cleanup).
    /// </summary>
    public void ForceDisable()
    {
        if (!OperatingSystem.IsWindows())
            return;

        ForceDisableWindows();
    }

    [SupportedOSPlatform("windows")]
    private void ForceDisableWindows()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(InternetSettingsKey, writable: true);
            if (key is null)
                return;
            key.SetValue("ProxyEnable", 0, RegistryValueKind.DWord);
            NotifyInternetOptionChanged();
            _applied = false;
        }
        catch
        {
            // ignore
        }
    }

    [SupportedOSPlatform("windows")]
    private static void NotifyInternetOptionChanged()
    {
        try
        {
            InternetSetOption(IntPtr.Zero, InternetOptionSettingsChanged, IntPtr.Zero, 0);
            InternetSetOption(IntPtr.Zero, InternetOptionRefresh, IntPtr.Zero, 0);
        }
        catch
        {
            // optional notify
        }
    }

    private const int InternetOptionSettingsChanged = 39;
    private const int InternetOptionRefresh = 37;

    [DllImport("wininet.dll", SetLastError = true)]
    private static extern bool InternetSetOption(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);
}
