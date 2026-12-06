using Neoray.Protocols.Parsing;
using Neoray.Protocols.Models;
using Xunit;

namespace Neoray.Engine.Tests;

public class ShareLinkParserTests
{
    [Fact]
    public void Parses_Vless()
    {
        var link = "vless://05a6a8cb-b2be-42fd-90b1-0fe23adb9576@example.com:443?encryption=none&security=tls&type=ws&host=example.com&path=%2F#Node1";
        var p = ShareLinkParser.Parse(link);
        Assert.NotNull(p);
        Assert.Equal(ProtocolType.VLESS, p!.Type);
        Assert.Equal("example.com", p.Address);
        Assert.Equal(443, p.Port);
        Assert.Equal("Node1", p.Name);
    }

    [Fact]
    public void Parses_Hy2()
    {
        var link = "hy2://secret@host.example:443?sni=host.example#Hy";
        var p = ShareLinkParser.Parse(link);
        Assert.NotNull(p);
        Assert.Equal(ProtocolType.Hysteria2, p!.Type);
    }

    [Fact]
    public void Parses_Many_From_Base64_List()
    {
        var raw = "vless://05a6a8cb-b2be-42fd-90b1-0fe23adb9576@a.com:443?encryption=none&security=tls#A\n" +
                  "trojan://pass@b.com:443?security=tls#B";
        var b64 = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(raw));
        var list = SubscriptionBodyParser.Parse(b64);
        Assert.True(list.Count >= 2);
    }
}
