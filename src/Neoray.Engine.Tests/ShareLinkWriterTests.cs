using Neoray.Protocols.Models;
using Neoray.Protocols.Parsing;
using Xunit;

namespace Neoray.Engine.Tests;

public class ShareLinkWriterTests
{
    [Theory]
    [InlineData("vless://05a6a8cb-b2be-42fd-90b1-0fe23adb9576@example.com:443?encryption=none&security=reality&type=tcp&headerType=none&flow=xtls-rprx-vision&sni=www.microsoft.com&fp=chrome&pbk=abc123&sid=6ba8#Reality%20Node")]
    [InlineData("vless://05a6a8cb-b2be-42fd-90b1-0fe23adb9576@cdn.example.com:443?encryption=none&security=tls&type=ws&host=a.example.com&path=%2Fws%3Fed%3D2048&sni=a.example.com#WS")]
    [InlineData("vless://05a6a8cb-b2be-42fd-90b1-0fe23adb9576@example.com:443?security=tls&type=grpc&serviceName=grpcsvc&mode=multi&sni=example.com#gRPC")]
    [InlineData("trojan://p%40ss@example.com:443?security=tls&sni=example.com&type=tcp#Trojan")]
    [InlineData("hy2://secret@example.com:8443?sni=example.com&obfs=salamander&obfs-password=xyz#HY2")]
    [InlineData("tuic://05a6a8cb-b2be-42fd-90b1-0fe23adb9576:pw@example.com:443?sni=example.com&alpn=h3&congestion_control=bbr#TUIC")]
    [InlineData("ss://YWVzLTI1Ni1nY206cGFzcw@example.com:8388#SS")]
    public void Write_RoundTripsAllFields(string link)
    {
        var a = ShareLinkParser.Parse(link)!;
        var written = ShareLinkWriter.Write(a)!;
        var b = ShareLinkParser.Parse(written)!;
        AssertSame(a, b);
    }

    [Fact]
    public void Write_Vmess_RoundTripsAndKeepsAid()
    {
        var json = """{"v":"2","ps":"VM","add":"example.com","port":"443","id":"05a6a8cb-b2be-42fd-90b1-0fe23adb9576","aid":"0","scy":"auto","net":"ws","type":"none","host":"h.example.com","path":"/v","tls":"tls","sni":"h.example.com"}""";
        var link = "vmess://" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(json));
        var a = ShareLinkParser.Parse(link)!;
        a.Name = "Edited";
        a.Port = 8443;
        var b = ShareLinkParser.Parse(ShareLinkWriter.Write(a)!)!;
        Assert.Equal("Edited", b.Name);
        Assert.Equal(8443, b.Port);
        Assert.Equal("ws", b.Network);
        Assert.Equal("/v", b.Path);
        Assert.Contains("aid", b.ExtraJson);
    }

    [Fact]
    public void Write_Edit_KeepsUnknownParams()
    {
        var a = ShareLinkParser.Parse("vless://05a6a8cb-b2be-42fd-90b1-0fe23adb9576@old.example.com:443?security=tls&type=tcp&headerType=http&foo=bar#Old")!;
        a.Address = "new.example.com";
        a.Sni = "new.example.com";
        a.Name = "سرور تازه";
        var written = ShareLinkWriter.Write(a)!;
        Assert.Contains("headerType=http", written);
        Assert.Contains("foo=bar", written);
        var b = ShareLinkParser.Parse(written)!;
        Assert.Equal("new.example.com", b.Address);
        Assert.Equal("new.example.com", b.Sni);
        Assert.Equal("سرور تازه", b.Name);
    }

    [Fact]
    public void ShareLink_PrefersStoredLink()
    {
        var p = new ProxyProfile { Type = ProtocolType.Naive, RawShareLink = "naive+https://u:p@example.com:443#N" };
        Assert.Equal(p.RawShareLink, ShareLinkWriter.ShareLink(p));
    }

    private static void AssertSame(ProxyProfile a, ProxyProfile b)
    {
        Assert.Equal(a.Type, b.Type);
        Assert.Equal(a.Name, b.Name);
        Assert.Equal(a.Address, b.Address);
        Assert.Equal(a.Port, b.Port);
        Assert.Equal(a.Uuid, b.Uuid);
        Assert.Equal(a.Password, b.Password);
        Assert.Equal(a.Encryption ?? "none", b.Encryption ?? "none");
        Assert.Equal(a.Flow, b.Flow);
        Assert.Equal(a.Network, b.Network);
        Assert.Equal(a.Security, b.Security);
        Assert.Equal(a.Sni, b.Sni);
        Assert.Equal(a.Fp, b.Fp);
        Assert.Equal(a.Alpn, b.Alpn);
        Assert.Equal(a.PublicKey, b.PublicKey);
        Assert.Equal(a.ShortId, b.ShortId);
        Assert.Equal(a.Path, b.Path);
        Assert.Equal(a.Host, b.Host);
        Assert.Equal(a.ServiceName, b.ServiceName);
        Assert.Equal(a.ExtraJson, b.ExtraJson);
    }
}
