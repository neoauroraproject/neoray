using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Neoray.Protocols.Models;
using Neoray.Protocols.Parsing;

namespace Neoray.Engine.Services;

/// <summary>
/// A server as a complete, ready-to-run JSON config: Xray where Xray can run it (v2rayN, v2rayNG and
/// most clients take that), sing-box for what only sing-box speaks. Holds the server and two local
/// ports, nothing of this PC's settings.
/// </summary>
public static class ConfigExport
{
    private const int LocalPort = 10808;

    private static readonly JsonSerializerOptions Pretty = new()
    {
        WriteIndented = true,
        // Persian names stay readable instead of turning into \u escapes.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static bool UsesSingBox(ProxyProfile p) =>
        CoreSelector.RequiresSingBox(p.Type) || ExtraJson.IsInsecure(p) && !CoreSelector.RequiresXray(p);

    /// <summary>False for OpenVPN and the Windows VPNs: they have no JSON form.</summary>
    public static bool CanExport(ProxyProfile p) => !VpnConfigParser.IsCarrier(p.Type) && p.Type is not (ProtocolType.Naive or ProtocolType.Custom);

    public static string? Write(ProxyProfile p) => Build(p)?.ToJsonString(Pretty);

    /// <summary>Several servers as one list, the way panels send a JSON subscription.</summary>
    public static string? Write(IEnumerable<ProxyProfile> profiles)
    {
        var all = profiles.Select(Build).OfType<JsonNode>().ToArray();
        return all.Length switch
        {
            0 => null,
            1 => all[0].ToJsonString(Pretty),
            _ => new JsonArray(all).ToJsonString(Pretty),
        };
    }

    private static JsonObject? Build(ProxyProfile p)
    {
        if (!CanExport(p))
            return null;
        try
        {
            return UsesSingBox(p) ? SingBoxConfigBuilder.BuildStandalone(p, LocalPort) : XrayConfigBuilder.BuildStandalone(p, LocalPort);
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }
}
