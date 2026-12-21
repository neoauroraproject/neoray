namespace Neoray.Engine.Models;

/// <summary>Policy group / balancer metadata (v2rayN-inspired).</summary>
public sealed class PolicyGroup
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public List<string> ChildProfileIds { get; set; } = [];
    /// <summary>leastPing | roundRobin | random</summary>
    public string Strategy { get; set; } = "leastPing";
}

/// <summary>Ordered proxy chain.</summary>
public sealed class ProxyChain
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public List<string> ProfileIds { get; set; } = [];
}
