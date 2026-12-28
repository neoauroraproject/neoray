using System.Text.Json.Nodes;
using Neoray.Engine.Models;
using Neoray.Engine.Services;
using Neoray.Protocols.Parsing;
using Xunit;

namespace Neoray.Engine.Tests;

/// <summary>
/// Android had sing-box only: servers with VLESS encryption pinged fine, "connected", and passed nothing.
/// </summary>
public sealed class PhoneTunnelTests
{
    private const string U = "05a6a8cb-b2be-42fd-90b1-0fe23adb9576";

    private static Task<PhoneTunnel> Build(string link) =>
        PhoneTunnel.BuildAsync(ShareLinkParser.Parse(link)!, new AppSettings { ClashApiPort = 0 }, [], null);

    [Theory]
    [InlineData("vless://" + U + "@127.0.0.1:2073?encryption=mlkem768x25519plus.native.0rtt.AAAA&security=none&type=tcp&headerType=none#PQ")]
    [InlineData("vless://" + U + "@127.0.0.1:443?encryption=none&security=tls&type=xhttp&path=%2Fx#X")]
    [InlineData("vless://" + U + "@127.0.0.1:443?encryption=none&security=reality&pbk=abc&sni=a.com&type=tcp#R")]
    public async Task XrayOnlyServers_GoThroughXray(string link)
    {
        var plan = await Build(link);
        var xray = JsonNode.Parse(plan.XrayConfig!)!;
        var proxy = JsonNode.Parse(plan.SingBoxConfig)!["outbounds"]![0]!;
        Assert.Equal("socks", (string?)proxy["type"]);
        Assert.Equal((int)xray["inbounds"]![0]!["port"]!, (int)proxy["server_port"]!);
        Assert.Equal("127.0.0.1", (string?)xray["outbounds"]![0]!["settings"]!["address"]);
        Assert.DoesNotContain("null", plan.SingBoxConfig);
    }

    [Theory]
    [InlineData("vless://" + U + "@example.com:443?encryption=none&security=tls&type=ws&path=%2F#W")]
    [InlineData("hysteria2://pw@example.com:443?sni=a.com#H")]
    public async Task OtherServers_StayOnSingBoxAlone(string link)
    {
        var plan = await Build(link);
        Assert.Null(plan.XrayConfig);
        Assert.NotEqual("socks", (string?)JsonNode.Parse(plan.SingBoxConfig)!["outbounds"]![0]!["type"]);
    }

    [Fact]
    public async Task ServerName_IsResolvedBeforeTheTunnel_AndKeptAsSni()
    {
        var plan = await Build($"vless://{U}@localhost:443?encryption=none&security=tls&type=xhttp&path=%2Fx#X");
        var o = JsonNode.Parse(plan.XrayConfig!)!["outbounds"]![0]!;
        Assert.Equal("127.0.0.1", (string?)o["settings"]!["address"]);
        Assert.Equal("localhost", (string?)o["streamSettings"]!["tlsSettings"]!["serverName"]);
        Assert.Equal("localhost", (string?)o["streamSettings"]!["xhttpSettings"]!["host"]);
    }

    [Fact]
    public void ChainPort_IsFreeForUdpToo()
    {
        for (var i = 0; i < 50; i++)
        {
            var end = new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, ServerAddress.FreeLoopbackPort());
            using var udp = new System.Net.Sockets.UdpClient(end);
            var tcp = new System.Net.Sockets.TcpListener(end);
            tcp.Start();
            tcp.Stop();
        }
    }
}
