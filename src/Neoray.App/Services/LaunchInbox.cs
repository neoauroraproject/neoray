using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Neoray.App.Services;

/// <summary>
/// What Neoray was opened with: a double-clicked <c>.neoray</c> file (or any config file), or a
/// <c>neoray://</c> / <c>hmray://</c> link from a browser or a Telegram button. Only one Neoray runs,
/// so a second launch leaves its items here and wakes the running window, which takes them.
/// </summary>
public static class LaunchInbox
{
    private static readonly string[] LinkSchemes = ["neoray://", "hmray://"];

    /// <summary>Neoray's data root when NEORAY_HOME isn't set (same as PathsService).</summary>
    public static string DefaultRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Neoray");

    private static string Folder(string root) => Path.Combine(root, "inbox");

    /// <summary>A file to import or a Neoray/HMRay link; never a switch like --resume-tun.</summary>
    public static bool IsImportArg(string? arg)
    {
        if (string.IsNullOrWhiteSpace(arg)) return false;
        arg = arg.Trim().Trim('"');
        if (arg.StartsWith('-') || arg.StartsWith('/')) return false;
        if (LinkSchemes.Any(s => arg.StartsWith(s, StringComparison.OrdinalIgnoreCase))) return true;
        try
        {
            return File.Exists(arg);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Import args as they should be handled: files as full paths, links as they are.</summary>
    public static List<string> Normalize(IEnumerable<string> args) =>
        args.Where(IsImportArg)
            .Select(a => a.Trim().Trim('"'))
            .Select(a => LinkSchemes.Any(s => a.StartsWith(s, StringComparison.OrdinalIgnoreCase)) ? a : Path.GetFullPath(a))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>Second launch: leave the items for the running Neoray.</summary>
    public static void Post(string root, IReadOnlyCollection<string> items)
    {
        if (items.Count == 0) return;
        var dir = Folder(root);
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(dir, $"{DateTime.UtcNow.Ticks:D20}-{Guid.NewGuid():N}.tmp");
        File.WriteAllLines(tmp, items);
        File.Move(tmp, Path.ChangeExtension(tmp, ".txt")); // appears whole, never half-written
    }

    /// <summary>Running Neoray: take (and remove) everything left by other launches, oldest first.</summary>
    public static List<string> Take(string root)
    {
        var items = new List<string>();
        var dir = Folder(root);
        if (!Directory.Exists(dir)) return items;
        foreach (var file in Directory.GetFiles(dir, "*.txt").OrderBy(f => f, StringComparer.Ordinal))
        {
            try
            {
                items.AddRange(File.ReadAllLines(file).Where(l => !string.IsNullOrWhiteSpace(l)));
                File.Delete(file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Still being written or locked: picked up on the next wake.
            }
        }
        return items;
    }
}
