using System.Text.Json.Nodes;
using Neoray.Engine.Models;
using Neoray.Engine.Services;
using Neoray.Protocols.Models;
using Neoray.Protocols.Parsing;
using Xunit;

namespace Neoray.Engine.Tests;

/// <summary>
/// VLESS post-quantum encryption is Xray-only: sing-box silently dropped it and the server reset
/// every connection. Such servers go to Xray, and in TUN mode through sing-box → local Xray.
/// </summary>
public sealed class XrayChainTests
{
    private const string MlKemLink =
        "vless://05a6a8cb-b2be-42fd-90b1-0fe23adb9576@example.com:2073?encryption=mlkem768x25519plus.native.0rtt.AAAA&security=none&type=tcp#PQ";

    [Fact]
    public void MlKemVless_RequiresXray_AndIsSelectedEvenWhenSingBoxPreferred()
    {
        var p = ShareLinkParser.Parse(MlKemLink)!;
        Assert.True(CoreSelector.RequiresXray(p));
        Assert.Equal(CoreKind.Xray, new CoreSelector().Select(p, new AppSettings { CorePreference = CoreKind.SingBox }));
    }

    [Theory]
    [InlineData("none")]
    [InlineData("")]
    [InlineData(null)]
    public void PlainVless_StaysOnPreferredCore(string? encryption)
    {
        var p = new ProxyProfile { Type = ProtocolType.VLESS, Address = "a.com", Port = 443, Encryption = encryption };
        Assert.False(CoreSelector.RequiresXray(p));
        Assert.Equal(CoreKind.SingBox, new CoreSelector().Select(p, new AppSettings { CorePreference = CoreKind.SingBox }));
    }

    [Fact]
    public void XhttpTransport_RequiresXray()
    {
        var p = new ProxyProfile { Type = ProtocolType.VLESS, Address = "a.com", Port = 443, Network = "xhttp", Path = "/x" };
        Assert.True(CoreSelector.RequiresXray(p));
        var json = JsonNode.Parse(new XrayConfigBuilder().BuildChainHelper(p, 40000))!;
        var stream = json["outbounds"]![0]!["streamSettings"]!;
        Assert.Equal("xhttp", (string?)stream["network"]);
        Assert.Equal("/x", (string?)stream["xhttpSettings"]!["path"]);
    }

    [Fact]
    public void ChainHelper_KeepsEncryption_AndListensOnLoopbackOnly()
    {
        var p = ShareLinkParser.Parse(MlKemLink)!;
        var json = JsonNode.Parse(new XrayConfigBuilder().BuildChainHelper(p, 40001))!;

        var inbound = json["inbounds"]![0]!;
        Assert.Equal("127.0.0.1", (string?)inbound["listen"]);
        Assert.Equal(40001, (int)inbound["port"]!);

        var user = json["outbounds"]![0]!["settings"]!["vnext"]![0]!["users"]![0]!;
        Assert.StartsWith("mlkem768x25519plus", (string?)user["encryption"]);
    }

    [Fact]
    public void SingBoxTun_WithChain_ForwardsToXray_AndKeepsXrayOutOfTheTunnel()
    {
        var p = ShareLinkParser.Parse(MlKemLink)!;
        var settings = new AppSettings { ClashApiPort = 0, MuxEnabled = true };
        var hop = new ChainHop(40002, "xray.exe", ["203.0.113.7"]);
        var json = JsonNode.Parse(new SingBoxConfigBuilder().Build(p, settings, null, includeTun: true, chain: hop))!;

        var proxy = json["outbounds"]![0]!;
        Assert.Equal("socks", (string?)proxy["type"]);
        Assert.Equal(40002, (int)proxy["server_port"]!);
        Assert.Null(proxy["multiplex"]);

        var rules = json["route"]!["rules"]!.AsArray();
        var hijack = IndexOf(rules, r => (string?)r["action"] == "hijack-dns");
        var byProcess = IndexOf(rules, r => r["process_name"]?[0]?.GetValue<string>() == "xray.exe");
        var byIp = IndexOf(rules, r => r["ip_cidr"]?[0]?.GetValue<string>() == "203.0.113.7/32");
        Assert.InRange(byProcess, 0, hijack - 1);
        Assert.InRange(byIp, 0, hijack - 1);
        Assert.Equal("direct", (string?)rules[byProcess]!["outbound"]);
    }

    private static int IndexOf(JsonArray arr, Func<JsonNode, bool> match)
    {
        for (var i = 0; i < arr.Count; i++)
            if (arr[i] is { } n && match(n))
                return i;
        return -1;
    }
}
