using System.Reflection;
using Microsoft.Win32;

namespace Neoray.Engine.Services;

/// <summary>This PC as a subscription panel sees it.</summary>
public static class WindowsDevice
{
    public static DeviceIdentity Read()
    {
        var os = Environment.OSVersion.Version;
        var build = $"{os.Major}.{os.Minor}.{os.Build}";
        var version = (Assembly.GetEntryAssembly() ?? typeof(WindowsDevice).Assembly).GetName().Version ?? new Version(0, 0, 0);
        // Machine name as the fallback only seeds the hash; it is never sent.
        var machine = Value(@"SOFTWARE\Microsoft\Cryptography", "MachineGuid") ?? Environment.MachineName;
        return new DeviceIdentity(
            DeviceIdentity.HashId(machine),
            "Windows",
            os.Build >= 22000 ? $"11_{build}" : $"{os.Major}_{build}",
            Value(@"HARDWARE\DESCRIPTION\System\BIOS", "SystemProductName") ?? "PC",
            version.ToString(3));
    }

    private static string? Value(string key, string name)
    {
        if (!OperatingSystem.IsWindows())
            return null;
        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var k = hklm.OpenSubKey(key);
            return k?.GetValue(name) as string is { Length: > 0 } s ? s : null;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }
}
