namespace Neoray.Engine.Models;

public sealed class RouteRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public MatchType MatchType { get; set; }

    public string Pattern { get; set; } = string.Empty;

    public RuleAction Action { get; set; } = RuleAction.Proxy;

    public int SortOrder { get; set; }

    public bool Enabled { get; set; } = true;

    public string? Remark { get; set; }
}
