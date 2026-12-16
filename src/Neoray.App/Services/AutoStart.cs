using System.Diagnostics;
using System.Security;
using System.Text;
using Microsoft.Win32;

namespace Neoray.App.Services;

/// <summary>
/// Start with Windows. Neoray's manifest asks for administrator rights, and Windows silently skips
/// such programs in the Run key at logon, so a scheduled task with "highest privileges" is used.
/// </summary>
internal static class AutoStart
{
    private const string TaskName = "Neoray";
    public const string Arg = "--autostart";

    public static void Set(bool enable)
    {
        if (!OperatingSystem.IsWindows())
            return;

        RemoveLegacyRunKey();
        try
        {
            if (enable)
                CreateTask();
            else
                RunSchtasks($"/Delete /TN \"{TaskName}\" /F");
        }
        catch (Exception ex)
        {
            FileLog.Write("autostart", ex.Message);
        }
    }

    private static void CreateTask()
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe))
            return;

        var user = SecurityElement.Escape($"{Environment.UserDomainName}\\{Environment.UserName}");
        // No time limit, runs on battery, starts 10 s after logon so the network is up.
        var xml = $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo><Description>Start Neoray when you sign in.</Description></RegistrationInfo>
              <Triggers>
                <LogonTrigger><Enabled>true</Enabled><UserId>{user}</UserId><Delay>PT10S</Delay></LogonTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author"><UserId>{user}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>6</Priority>
                <StartWhenAvailable>true</StartWhenAvailable>
              </Settings>
              <Actions Context="Author">
                <Exec><Command>{SecurityElement.Escape(exe)}</Command><Arguments>{Arg}</Arguments></Exec>
              </Actions>
            </Task>
            """;
        var file = Path.Combine(Path.GetTempPath(), $"neoray-task-{Guid.NewGuid():N}.xml");
        File.WriteAllText(file, xml, Encoding.Unicode);
        try
        {
            RunSchtasks($"/Create /TN \"{TaskName}\" /XML \"{file}\" /F");
        }
        finally
        {
            try { File.Delete(file); } catch { /* temp file */ }
        }
    }

    private static void RunSchtasks(string args)
    {
        var psi = new ProcessStartInfo("schtasks.exe", args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        using var p = Process.Start(psi)!;
        var err = p.StandardError.ReadToEnd();
        p.WaitForExit(15000);
        if (p.ExitCode != 0 && !args.StartsWith("/Delete", StringComparison.Ordinal))
            throw new InvalidOperationException($"schtasks failed ({p.ExitCode}): {err.Trim()}");
    }

    private static void RemoveLegacyRunKey()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
            key?.DeleteValue("Neoray", throwOnMissingValue: false);
        }
        catch
        {
            // Not fatal.
        }
    }
}
