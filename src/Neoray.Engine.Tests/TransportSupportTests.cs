using System.Text.Json.Nodes;
using Neoray.Engine.Models;
using Neoray.Engine.Services;
using Neoray.Protocols.Parsing;
using Xunit;

namespace Neoray.Engine.Tests;

/// <summary>Transport and protocol options share links carry, as each core expects them.</summary>
public sealed class TransportSupportTests
{
    private const string U = "05a6a8cb-b2be-42fd-90b1-0fe23adb9576";

    private static JsonNode SingBoxProxy(string link, out JsonNode root)
    {
        root = JsonNode.Parse(new SingBoxConfigBuilder().Build(ShareLinkParser.Parse(link)!, new AppSettings { ClashApiPort = 0 }))!;
        return (root["endpoints"] ?? root["outbounds"])![0]!;
    }

    private static JsonNode XrayStream(string link) =>
        JsonNode.Parse(new XrayConfigBuilder().Build(ShareLinkParser.Parse(link)!, new AppSettings()))!["outbounds"]![0]!["streamSettings"]!;

    [Fact]
    public void HttpUpgrade_SingBox_HostIsAString_AndEarlyDataLeavesThePath()
    {
        var t = SingBoxProxy($"vless://{U}@ex.com:80?encryption=none&security=none&type=httpupgrade&host=cdn.ex.com&path=%2Fup%3Fed%3D2048#a", out _)["transport"]!;
        Assert.Equal("httpupgrade", (string?)t["type"]);
        Assert.Equal("cdn.ex.com", (string?)t["host"]);
        Assert.Equal("/up", (string?)t["path"]);
    }

    [Fact]
    public void HttpUpgrade_Xray_UsesHttpupgradeSettings()
    {
        var s = XrayStream($"trojan://pw@ex.com:443?security=tls&type=httpupgrade&host=cdn.ex.com&path=%2Ft#t");
        Assert.Equal("httpupgrade", (string?)s["network"]);
        Assert.Equal("/t", (string?)s["httpupgradeSettings"]!["path"]);
        Assert.Equal("cdn.ex.com", (string?)s["httpupgradeSettings"]!["host"]);
    }

    [Fact]
    public void WebSocket_EarlyData_BecomesTransportFields()
    {
        var t = SingBoxProxy($"vless://{U}@ex.com:443?encryption=none&security=tls&type=ws&path=%2Fws%3Fed%3D2048#a", out _)["transport"]!;
        Assert.Equal("/ws", (string?)t["path"]);
        Assert.Equal(2048, (int)t["max_early_data"]!);
        Assert.Equal("Sec-WebSocket-Protocol", (string?)t["early_data_header_name"]);
    }

    [Fact]
    public void AllowInsecure_ReachesSingBox_AndIsLeftOutForXray()
    {
        const string link = "trojan://pw@ex.com:443?security=tls&type=tcp&allowInsecure=1#t";
        Assert.True((bool)SingBoxProxy(link, out _)["tls"]!["insecure"]!);
        // Xray removed allowInsecure and refuses to start on a config that has it.
        Assert.Null(XrayStream(link)["tlsSettings"]!["allowInsecure"]);
    }

    [Fact]
    public void TcpHttpHeader_And_Kcp_GoToXray()
    {
        var tcpHttp = ShareLinkParser.Parse($"vless://{U}@ex.com:80?encryption=none&security=none&type=tcp&headerType=http&host=fast.com&path=%2F#a")!;
        Assert.True(CoreSelector.RequiresXray(tcpHttp));
        var s = XrayStream(tcpHttp.RawShareLink!);
        Assert.Equal("http", (string?)s["tcpSettings"]!["header"]!["type"]);

        var plainTcp = ShareLinkParser.Parse($"vless://{U}@ex.com:80?encryption=none&security=none&type=tcp#a")!;
        Assert.False(CoreSelector.RequiresXray(plainTcp));
    }

    [Fact]
    public void Reality_GoesToXray()
    {
        var p = ShareLinkParser.Parse($"vless://{U}@ex.com:443?encryption=none&security=reality&type=tcp&sni=google.com&fp=chrome&pbk=SbVKOEMjK0sIlbwg4akyBg5mL5KZwwB-ed4eEE7YnRc&sid=1bc6#r")!;
        Assert.True(CoreSelector.RequiresXray(p));
        Assert.Equal(CoreKind.Xray, new CoreSelector().Select(p, new AppSettings { CorePreference = CoreKind.SingBox }));
    }

    [Fact]
    public void GrpcMultiMode_ReachesXray()
    {
        var s = XrayStream($"vless://{U}@ex.com:443?encryption=none&security=tls&type=grpc&serviceName=gs&mode=multi#a");
        Assert.True((bool)s["grpcSettings"]!["multiMode"]!);
    }

    [Fact]
    public void Hysteria2_Obfs_And_Hysteria1_AreDistinct()
    {
        var hy2 = SingBoxProxy("hy2://pw@ex.com:443?sni=ex.com&obfs=salamander&obfs-password=xyz#h", out _);
        Assert.Equal("salamander", (string?)hy2["obfs"]!["type"]);
        Assert.Equal("xyz", (string?)hy2["obfs"]!["password"]);

        var hy1 = SingBoxProxy("hysteria://ex.com:443?auth=abc&peer=ex.com&upmbps=20&downmbps=100#h1", out _);
        Assert.Equal("hysteria", (string?)hy1["type"]);
        Assert.Equal("abc", (string?)hy1["auth_str"]);
        Assert.Equal(100, (int)hy1["down_mbps"]!);
    }

    [Fact]
    public void WireGuard_IsAnEndpoint_ForSingBox113()
    {
        var wg = SingBoxProxy("wireguard://cHJpdg%3D%3D@ex.com:51820?publickey=cHVi&address=10.0.0.2%2F32&reserved=1,2,3#w", out var root);
        Assert.NotNull(root["endpoints"]);
        Assert.DoesNotContain(root["outbounds"]!.AsArray(), o => (string?)o!["type"] == "wireguard");
        Assert.Equal("proxy", (string?)wg["tag"]);
        Assert.Equal(51820, (int)wg["peers"]![0]!["port"]!);
        Assert.Equal(3, wg["peers"]![0]!["reserved"]!.AsArray().Count);
    }

    [Fact]
    public void Shadowsocks_Sip002Plugin_WithSlashBeforeQuery()
    {
        var b64 = Convert.ToBase64String("aes-256-gcm:pw"u8.ToArray());
        var ss = SingBoxProxy($"ss://{b64}@ex.com:8388/?plugin=obfs-local%3Bobfs%3Dhttp%3Bobfs-host%3Dbing.com#s", out _);
        Assert.Equal(8388, (int)ss["server_port"]!);
        Assert.Equal("obfs-local", (string?)ss["plugin"]);
        Assert.Equal("obfs=http;obfs-host=bing.com", (string?)ss["plugin_opts"]);
    }

    [Fact]
    public void AnyTls_KeepsTls_EvenWithSecurityNone()
    {
        var a = SingBoxProxy("anytls://pw@ex.com:443?sni=ex.com&security=none#a", out _);
        Assert.True((bool)a["tls"]!["enabled"]!);
    }
}
