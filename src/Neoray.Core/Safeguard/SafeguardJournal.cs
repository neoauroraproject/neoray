using System.Text.Json;

namespace Neoray.Engine.Safeguard;

/// <summary>
/// The user's original system values, written to disk *before* Safeguard changes anything.
/// If Neoray crashes or is killed while connected, the next start reads this file and puts
/// the system back. Only the first original value is kept: re-applying never overwrites it.
/// </summary>
public sealed class SafeguardJournalData
{
    public string? OriginalTimeZoneId { get; set; }

    /// <summary>Start value of the tzautoupdate service (3 = manual/trigger, 4 = disabled).</summary>
    public int? OriginalTzAutoUpdateStart { get; set; }

    public string? OriginalGeoName { get; set; }

    /// <summary>"Allow" / "Deny" from the location ConsentStore, or "" when the value was absent.</summary>
    public string? OriginalLocationConsent { get; set; }

    public bool IsEmpty =>
        OriginalTimeZoneId is null && OriginalTzAutoUpdateStart is null &&
        OriginalGeoName is null && OriginalLocationConsent is null;
}

public sealed class SafeguardJournal
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly string _path;
    private readonly object _lock = new();

    public SafeguardJournal(string path) => _path = path;

    public SafeguardJournalData Load()
    {
        lock (_lock)
        {
            try
            {
                if (File.Exists(_path))
                    return JsonSerializer.Deserialize<SafeguardJournalData>(File.ReadAllText(_path)) ?? new();
            }
            catch
            {
                // A corrupt journal must not block startup.
            }

            return new SafeguardJournalData();
        }
    }

    public void Update(Action<SafeguardJournalData> mutate)
    {
        lock (_lock)
        {
            var data = Load();
            mutate(data);
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(data, Json));
            File.Move(tmp, _path, overwrite: true);
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            try { File.Delete(_path); } catch { /* ignore */ }
        }
    }
}
