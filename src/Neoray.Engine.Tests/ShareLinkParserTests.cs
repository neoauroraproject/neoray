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

    /// <summary>
    /// Plain-text subscription (3x-ui style): the first line is a valid link, so the old "single
    /// link" shortcut took the whole body as one server named after every other line.
    /// </summary>
    [Fact]
    public void PlainTextList_StartingWithValidLink_GivesOneServerPerLine()
    {
        const string u = "05a6a8cb-b2be-42fd-90b1-0fe23adb9576";
        var body =
            $"vless://{u}@1.1.1.1:32317?encryption=none&security=none&type=tcp&headerType=http&path=%2F#pro01%20%7C%20307%20left\n" +
            $"vless://{u}@us.example.com:20988?encryption=none&security=reality&type=tcp&sni=a.com&pbk=abc&sid=6c#US\n" +
            $"vless://{u}@cf.example.com:2083?encryption=none&security=tls&type=ws&path=%2F&host=p.example.com#WS\n";

        var list = SubscriptionBodyParser.Parse(body);

        Assert.Equal(3, list.Count);
        Assert.Equal(["pro01 | 307 left", "US", "WS"], list.Select(p => p.Name));
        Assert.All(list, p => Assert.DoesNotContain('\n', p.Name));
        Assert.Null(ShareLinkParser.Parse(body));
    }
}
