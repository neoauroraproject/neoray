using Neoray.Engine.Models;
using Neoray.Protocols.Models;

namespace Neoray.Engine.Services;

/// <summary>What Android's tunnel service runs: sing-box, and Xray behind it when the server needs Xray.</summary>
public sealed record PhoneTunnel(string SingBoxConfig, string? XrayConfig)
{
    /// <summary>
    /// sing-box alone drops what it lacks (VLESS encryption, XHTTP…) and the server then answers
    /// nothing: a good ping, "connected", and no internet. Those servers go through Xray, as in TUN
    /// mode on Windows.
    /// </summary>
    public static async Task<PhoneTunnel> BuildAsync(ProxyProfile profile, AppSettings settings,
        IEnumerable<RouteRule> rules, string? ruleSetDir, CancellationToken ct = default)
    {
        var builder = new SingBoxConfigBuilder { RuleSetDir = ruleSetDir };
        if (CoreSelector.RequiresSingBox(profile.Type) || !CoreSelector.RequiresXray(profile))
            return new(builder.Build(profile, settings, rules, includeTun: true), null);

        await InsecureCertPin.ApplyAsync(profile, ct).ConfigureAwait(false);
        var ips = await ServerAddress.ResolveAsync(profile.Address, ct).ConfigureAwait(false);
        ServerAddress.Pin(profile, ips);
        // No process name: both cores live in the app's process, and Xray's sockets are protected.
        var hop = new ChainHop(ServerAddress.FreeLoopbackPort(), null, ips);
        return new(builder.Build(profile, settings, rules, includeTun: true, chain: hop),
            new XrayConfigBuilder().BuildChainHelper(profile, hop.SocksPort));
    }
}
