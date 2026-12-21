using System;
using System.IO;

namespace Neoray.App.Services;

/// <summary>
/// Append-only log in %LocalAppData%\Neoray\logs\neoray-YYYYMMDD.log: core output, connection
/// state, status messages and errors. Needed because an elevated instance can't be inspected from
/// outside, and the in-app Logs page is lost when the app exits. Keeps 7 days.
/// </summary>
public static class FileLog
{
    private static readonly object Gate = new();
    private static string? _dir;

    public static void Init(string logsDir)
    {
        _dir = logsDir;
        try
        {
            Directory.CreateDirectory(logsDir);
            foreach (var f in Directory.GetFiles(logsDir, "neoray-*.log"))
                if (File.GetLastWriteTime(f) < DateTime.Now.AddDays(-7))
                    File.Delete(f);
        }
        catch { /* logging must never break the app */ }
        Write("app", $"start · elevated={Elevator.IsElevated()} · args={string.Join(' ', App.StartupArgs)}");
    }

    /// <summary>A core log line worth keeping: warnings, errors, crashes.</summary>
    public static bool IsProblem(string? line) =>
        line is not null && (line.Contains("WARN", StringComparison.OrdinalIgnoreCase)
            || line.Contains("ERROR", StringComparison.OrdinalIgnoreCase)
            || line.Contains("FATAL", StringComparison.OrdinalIgnoreCase)
            || line.Contains("PANIC", StringComparison.OrdinalIgnoreCase)
            || line.Contains("failed", StringComparison.OrdinalIgnoreCase));

    public static void Write(string source, string message)
    {
        if (_dir is null || string.IsNullOrWhiteSpace(message))
            return;
        var line = $"{DateTime.Now:HH:mm:ss.fff} [{source}] {message.TrimEnd()}{Environment.NewLine}";
        lock (Gate)
        {
            try { File.AppendAllText(Path.Combine(_dir, $"neoray-{DateTime.Now:yyyyMMdd}.log"), line); }
            catch { /* disk full / locked: ignore */ }
        }
    }
}
