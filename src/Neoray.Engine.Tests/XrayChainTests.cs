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

        var server = json["outbounds"]![0]!["settings"]!;
        Assert.StartsWith("mlkem768x25519plus", (string?)server["encryption"]);
        Assert.Equal("example.com", (string?)server["address"]);
        Assert.Equal(2073, (int)server["port"]!);
    }

    private const string Uid = "05a6a8cb-b2be-42fd-90b1-0fe23adb9576";

    /// <summary>
    /// Xray 26.12 removed "vnext" / "servers": every VLESS, VMess, Trojan and Shadowsocks server
    /// stopped connecting for whoever had updated Xray. Address and user sit directly in settings.
    /// </summary>
    [Theory]
    [InlineData("vless://" + Uid + "@example.com:443?encryption=none&security=tls&type=tcp&flow=xtls-rprx-vision#a", "id")]
    [InlineData("trojan://pw@example.com:443?security=tls&type=tcp#a", "password")]
    [InlineData("ss://YWVzLTEyOC1nY206cHc=@example.com:443#a", "method")]
    public void XrayOutbounds_UseTheFlatForm(string link, string userKey)
    {
        var settings = JsonNode.Parse(new XrayConfigBuilder().BuildChainHelper(ShareLinkParser.Parse(link)!, 40003))!["outbounds"]![0]!["settings"]!;
        Assert.Null(settings["vnext"]);
        Assert.Null(settings["servers"]);
        Assert.Equal("example.com", (string?)settings["address"]);
        Assert.Equal(443, (int)settings["port"]!);
        Assert.False(string.IsNullOrEmpty((string?)settings[userKey]));
    }

    [Fact]
    public void XhttpExtra_AndCertificatePin_ReachXray()
    {
        var extra = Uri.EscapeDataString("{\"xPaddingBytes\":\"100-1000\"}");
        var p = ShareLinkParser.Parse($"vless://{Uid}@example.com:443?encryption=none&security=tls&type=xhttp&path=%2Fx&pcs=abcd&extra={extra}#a")!;
        var stream = JsonNode.Parse(new XrayConfigBuilder().BuildChainHelper(p, 40004))!["outbounds"]![0]!["streamSettings"]!;
        Assert.Equal("100-1000", (string?)stream["xhttpSettings"]!["extra"]!["xPaddingBytes"]);
        Assert.Equal("abcd", (string?)stream["tlsSettings"]!["pinnedPeerCertSha256"]);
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
