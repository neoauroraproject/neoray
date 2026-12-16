namespace Neoray.App.Services;

/// <summary>
/// Checks whether the process is running elevated (Administrator).
/// The app manifest requests requireAdministrator; this is a runtime safety net.
/// </summary>
public static class Elevator
{
    public static bool IsElevated()
    {
        if (!OperatingSystem.IsWindows()) return true;
        try
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            var principal = new System.Security.Principal.WindowsPrincipal(identity);
            return principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }

    /// <summary>
    /// Starts this exe again through UAC with <paramref name="arguments"/>. Returns false when the
    /// user cancels the prompt (or it can't be shown); the caller keeps running in that case.
    /// </summary>
    public static bool RelaunchElevated(string arguments)
    {
        var exe = Environment.ProcessPath;
        if (!OperatingSystem.IsWindows() || string.IsNullOrEmpty(exe))
            return false;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, arguments)
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = AppContext.BaseDirectory,
            });
            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false; // 1223 = UAC prompt cancelled
        }
    }
}
