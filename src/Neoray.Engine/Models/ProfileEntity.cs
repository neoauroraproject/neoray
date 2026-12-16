using Neoray.Protocols.Models;

namespace Neoray.Engine.Models;

/// <summary>
/// SQLite-backed profile row. Protocol fields are stored as JSON (<see cref="ProfileJson"/>).
/// </summary>
public sealed class ProfileEntity
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string GroupId { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public ProtocolType Protocol { get; set; }

    public string Address { get; set; } = string.Empty;

    public int Port { get; set; }

    /// <summary>Serialized <see cref="ProxyProfile"/> JSON for full fidelity.</summary>
    public string ProfileJson { get; set; } = "{}";

    public string? RawShareLink { get; set; }

    public int? LatencyMs { get; set; }

    public long TrafficUp { get; set; }

    public long TrafficDown { get; set; }

    public int SortOrder { get; set; }

    public DateTimeOffset UpdatedUtc { get; set; } = DateTimeOffset.UtcNow;
}
