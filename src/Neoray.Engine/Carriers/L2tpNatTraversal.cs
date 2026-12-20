using Microsoft.Win32;

namespace Neoray.Engine.Carriers;

/// <summary>
/// Windows won't speak L2TP/IPsec to a server behind NAT (most VPS and home routers) unless
/// PolicyAgent's AssumeUDPEncapsulationContextOnSendRule is 2: without it the dial ends in
/// error 809. A per-PC setting, so Neoray only changes it when asked.
/// </summary>
public static class L2tpNatTraversal
{
    private const string KeyPath = @"SYSTEM\CurrentControlSet\Services\PolicyAgent";
    private const string ValueName = "AssumeUDPEncapsulationContextOnSendRule";

    /// <summary>NAT-T allowed for servers (and this PC) behind NAT.</summary>
    public static bool IsEnabled()
    {
        if (!OperatingSystem.IsWindows())
            return false;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(KeyPath);
            return key?.GetValue(ValueName) is int v && v == 2;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Turns NAT-T on and restarts the IPsec services so it takes effect. Returns false when the
    /// services couldn't restart: then it applies after Windows restarts.
    /// </summary>
    public static async Task<bool> EnableAsync(CancellationToken ct = default)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("NAT-T is a Windows setting.");
        try
        {
            using var key = Registry.LocalMachine.CreateSubKey(KeyPath, writable: true);
            key.SetValue(ValueName, 2, RegistryValueKind.DWord);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException)
        {
            throw new InvalidOperationException("Neoray needs to run as administrator to change this Windows setting.");
        }

        var (code, _) = await CarrierNet.RunAsync("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command -",
            TimeSpan.FromSeconds(40), ct,
            "$ErrorActionPreference = 'Stop'\nRestart-Service -Name PolicyAgent -Force\nRestart-Service -Name IKEEXT -Force\n").ConfigureAwait(false);
        return code == 0;
    }
}
