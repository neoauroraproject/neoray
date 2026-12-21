namespace Neoray.Engine.Models;

public sealed class GroupEntity
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = string.Empty;

    public GroupType Type { get; set; } = GroupType.Local;

    public string? Url { get; set; }

    /// <summary>0 = disabled. Otherwise refresh interval in minutes.</summary>
    public int AutoUpdateMinutes { get; set; }

    public DateTimeOffset? LastUpdatedUtc { get; set; }

    public int SortOrder { get; set; }

    public string? Remark { get; set; }
}
