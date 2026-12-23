namespace Neoray.Engine.Models;

/// <summary>What the chosen programs do.</summary>
public enum AppRoutingMode
{
    /// <summary>No difference between programs.</summary>
    Off,

    /// <summary>The chosen programs skip the VPN.</summary>
    Skip,

    /// <summary>Only the chosen programs use the VPN; the rest go direct.</summary>
    Only,
}
