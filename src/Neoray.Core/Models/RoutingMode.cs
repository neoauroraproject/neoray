namespace Neoray.Engine.Models;

public enum RoutingMode
{
    /// <summary>Apply user route rules; unmatched goes to proxy.</summary>
    Smart,

    /// <summary>All traffic through proxy.</summary>
    Global,

    /// <summary>All traffic direct (no proxy).</summary>
    Direct,
}
