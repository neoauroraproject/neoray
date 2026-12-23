using System.Diagnostics;
using System.Text.Json.Nodes;
using Neoray.Engine.Models;
using Neoray.Engine.Services;
using Neoray.Protocols.Models;
using Neoray.Protocols.Parsing;
using Xunit;

namespace Neoray.Engine.Tests;

/// <summary>Xray and sing-box JSON in and out, and the "allow insecure" switch.</summary>
public sealed class JsonConfigTests
{
    private const string Uid = "05a6a8cb-b2be-42fd-90b1-0fe23adb9576";

    /// <summary>What Marzban, PasarGuard and others send as "Xray": a list of whole configs.</summary>
    private const string PanelXray = """
        [
          { "remarks": "🇩🇪 آلمان", "outbounds": [
            { "tag": "proxy", "protocol": "vless",
              "settings": { "vnext": [ { "address": "de.example.com", "port": 443,
                "users": [ { "id": "05a6a8cb-b2be-42fd-90b1-0fe23adb9576", "encryption": "none", "flow": "xtls-rprx-vision" } ] } ] },
              "streamSettings": { "network": "tcp", "security": "reality",
                "realitySettings": { "serverName": "sni.example.com", "fingerprint": "chrome", "publicKey": "PBK", "shortId": "ab", "spiderX": "/" } } },
            { "tag": "direct", "protocol": "freedom" }, { "tag": "block", "protocol": "blackhole" } ] },
          { "remarks": "XHTTP", "outbounds": [
            { "tag": "proxy", "protocol": "vless",
              "settings": { "address": "x.example.com", "port": 2087, "id": "05a6a8cb-b2be-42fd-90b1-0fe23adb9576", "encryption": "mlkem768x25519plus.native.0rtt.AAAA" },
              "streamSettings": { "network": "xhttp", "security": "tls",
                "tlsSettings": { "serverName": "x.example.com", "alpn": ["h2","http/1.1"], "allowInsecure": true },
                "xhttpSettings": { "path": "/p", "host": "h.example.com", "mode": "packet-up", "extra": { "xPaddingBytes": "100-1000" } } } } ] },
          { "remarks": "SS", "outbounds": [
            { "protocol": "shadowsocks", "settings": { "servers": [ { "address": "s.example.com", "port": 8388, "method": "aes-256-gcm", "password": "pw" } ] } } ] },
        ]
        """;

    [Fact]
    public void PanelXrayList_GivesOneNamedServerPerConfig()
    {
        var list = SubscriptionBodyParser.Parse(PanelXray);
        Assert.Equal(["🇩🇪 آلمان", "XHTTP", "SS"], list.Select(p => p.Name));
        Assert.All(list, p => Assert.False(string.IsNullOrEmpty(p.RawShareLink)));

        var reality = list[0];
        Assert.Equal(("de.example.com", 443, Uid, "xtls-rprx-vision"), (reality.Address, reality.Port, reality.Uuid, reality.Flow));
        Assert.Equal(("reality", "PBK", "ab", "sni.example.com"), (reality.Security, reality.PublicKey, reality.ShortId, reality.Sni));

        var x = list[1];
        Assert.Equal(("xhttp", "/p", "h.example.com", "h2,http/1.1"), (x.Network, x.Path, x.Host, x.Alpn));
        Assert.StartsWith("mlkem768", x.Encryption);
        Assert.True(ExtraJson.IsInsecure(x));
        Assert.Contains("xPaddingBytes", ExtraJson.Get(x, "extra"));
        Assert.Equal("packet-up", ExtraJson.Get(x, "mode"));

        Assert.Equal(("aes-256-gcm", "pw"), (list[2].Encryption, list[2].Password));
    }

    [Fact]
    public void PanelXrayList_AlsoComesBase64()
    {
        var body = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(PanelXray));
        Assert.Equal(3, SubscriptionBodyParser.Parse(body).Count);
    }

    [Fact]
    public void SingBoxConfig_KeepsWhatTheServersNeed()
    {
        var list = SubscriptionBodyParser.Parse("""
            { "outbounds": [
              { "type": "selector", "tag": "select", "outbounds": ["a"] },
              { "type": "hysteria2", "tag": "HY", "server": "h.example.com", "server_port": 443, "password": "pw",
                "obfs": { "type": "salamander", "password": "ob" }, "tls": { "enabled": true, "server_name": "sni.example.com", "insecure": true } },
              { "type": "vmess", "tag": "WS", "server": "w.example.com", "server_port": 80, "uuid": "05a6a8cb-b2be-42fd-90b1-0fe23adb9576", "security": "auto",
                "transport": { "type": "ws", "path": "/ws", "headers": { "Host": "cdn.example.com" }, "max_early_data": 2048 } },
              { "type": "direct", "tag": "direct" } ],
              "endpoints": [ { "type": "wireguard", "tag": "WG", "address": ["172.16.0.2/32"], "private_key": "PRIV", "mtu": 1280,
                "peers": [ { "address": "g.example.com", "port": 51820, "public_key": "PUB", "reserved": [1,2,3] } ] } ] }
            """);
        Assert.Equal(["HY", "WS", "WG"], list.Select(p => p.Name));
        Assert.True(ExtraJson.IsInsecure(list[0]));
        Assert.Equal("ob", ExtraJson.Get(list[0], "obfs-password"));
        Assert.Equal(("ws", "/ws?ed=2048", "cdn.example.com"), (list[1].Network, list[1].Path, list[1].Host));
        Assert.Equal(("g.example.com", 51820, "PRIV", "PUB"), (list[2].Address, list[2].Port, list[2].Password, list[2].PublicKey));
        Assert.Equal("1,2,3", ExtraJson.Get(list[2], "reserved"));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{ broken")]
    [InlineData("""{ "outbounds": [ { "protocol": "freedom" } ] }""")]
    [InlineData("""{ "outbounds": [ null, 3, "x", { "protocol": "vless" }, { "protocol": 5, "settings": [] } ] }""")]
    [InlineData("""{ "outbounds": [ { "protocol": "vless", "settings": { "vnext": "no" }, "streamSettings": [] } ] }""")]
    [InlineData("[[[[]]]]")]
    public void JsonWithoutServers_IsEmptyNotAnError(string json) => Assert.Empty(SubscriptionBodyParser.Parse(json));

    public static TheoryData<string> Links => new()
    {
        $"vless://{Uid}@example.com:443?encryption=none&security=tls&type=ws&sni=s.example.com&host=h.example.com&path=%2Fws&fp=chrome#WS",
        $"vless://{Uid}@example.com:443?encryption=none&security=reality&type=tcp&flow=xtls-rprx-vision&sni=s.example.com&fp=chrome&pbk=wbBPQcVPGWtgpDzNgKAAIKAbXiNUB1Ox5HoK0c4BXlY&sid=ab#R",
        $"vless://{Uid}@example.com:443?encryption=none&security=tls&type=xhttp&path=%2Fx&mode=auto&extra=%7B%22xPaddingBytes%22%3A%22100-1000%22%7D#X",
        $"vless://{Uid}@example.com:443?encryption=none&security=tls&type=grpc&serviceName=svc&mode=multi#G",
        "trojan://p%40ss@example.com:443?security=tls&type=tcp&sni=s.example.com#T",
        "ss://YWVzLTI1Ni1nY206cHc=@example.com:8388#SS",
        "hy2://pw@example.com:443?sni=s.example.com&insecure=1&obfs=salamander&obfs-password=ob#H",
        $"tuic://{Uid}:pw@example.com:443?sni=s.example.com&alpn=h3&congestion_control=bbr#TU",
        "socks5://user:pw@example.com:1080#SO",
        "wireguard://cGFzc3dvcmRwYXNzd29yZHBhc3N3b3JkcGFzc3dvcmQ%3D@example.com:51820?publickey=cGFzc3dvcmRwYXNzd29yZHBhc3N3b3JkcGFzc3dvcmQ%3D&address=172.16.0.2%2F32&mtu=1280#WG",
        $"vless://{Uid}@example.com:443?encryption=none&security=tls&type=tcp&allowInsecure=1#INS",
    };

    /// <summary>Exporting a server and reading it back changes nothing, and the real core accepts the export.</summary>
    [Theory]
    [MemberData(nameof(Links))]
    public void ExportedServer_ReadsBackTheSame(string link)
    {
        var before = ShareLinkParser.Parse(link)!;
        var json = ConfigExport.Write(before)!;
        var after = Assert.Single(SubscriptionBodyParser.Parse(json));

        Assert.Equal((before.Name, before.Type, before.Address, before.Port), (after.Name, after.Type, after.Address, after.Port));
        Assert.Equal((before.Uuid, before.Password, before.Username, before.Flow), (after.Uuid, after.Password, after.Username, after.Flow));
        Assert.Equal((before.Sni ?? before.Host ?? before.Address, before.PublicKey, before.ServiceName),
            (after.Sni ?? after.Address, after.PublicKey, after.ServiceName));
        Assert.Equal(ExtraJson.IsInsecure(before), ExtraJson.IsInsecure(after));
        Assert.Equal(ExtraJson.Get(before, "extra"), ExtraJson.Get(after, "extra"));

        AssertCoreAccepts(json, ConfigExport.UsesSingBox(before));
    }

    [Fact]
    public void ExportedGroup_ReadsBackAsAGroup()
    {
        var json = ConfigExport.Write(Links.Cast<object[]>().Select(l => ShareLinkParser.Parse((string)l[0])!))!;
        Assert.Equal(Links.Count, SubscriptionBodyParser.Parse(json).Count);
    }

    // ── allow insecure ─────────────────────────────────────────────────────

    [Fact]
    public void Insecure_IsWrittenAndRemoved_InEveryLinkKind()
    {
        foreach (var link in new[]
                 {
                     $"vless://{Uid}@example.com:443?security=tls&type=ws#a", "trojan://pw@example.com:443?security=tls#a",
                     "hy2://pw@example.com:443#a", $"tuic://{Uid}:pw@example.com:443#a", "anytls://pw@example.com:443#a",
                     "vmess://" + Convert.ToBase64String("""{"add":"a.com","port":"443","id":"05a6a8cb-b2be-42fd-90b1-0fe23adb9576","net":"ws","tls":"tls","ps":"a"}"""u8.ToArray()),
                 })
        {
            var p = ShareLinkParser.Parse(link)!;
            ExtraJson.SetInsecure(p, true);
            var on = ShareLinkParser.Parse(ShareLinkWriter.Write(p))!;
            Assert.True(ExtraJson.IsInsecure(on), link);
            Assert.True((bool)JsonNode.Parse(new SingBoxConfigBuilder().Build(on, new AppSettings { ClashApiPort = 0 }))!["outbounds"]![0]!["tls"]!["insecure"]!);
            Assert.Equal(CoreKind.SingBox, new CoreSelector().Select(on, new AppSettings { CorePreference = CoreKind.Xray }));

            ExtraJson.SetInsecure(on, false);
            Assert.False(ExtraJson.IsInsecure(ShareLinkParser.Parse(ShareLinkWriter.Write(on))!), link);
        }
    }

    [Fact]
    public async Task InsecureChoice_SurvivesASubscriptionRefresh()
    {
        var home = Directory.CreateTempSubdirectory("neoray-insecure");
        try
        {
            await using var db = new DatabaseService(new PathsService(home.FullName));
            await db.UpsertGroupAsync(new GroupEntity { Id = "g", Name = "g", Type = GroupType.Subscription });
            var link = $"vless://{Uid}@example.com:443?security=tls&type=ws#a";
            var mine = ShareLinkParser.Parse(link)!;
            ExtraJson.SetInsecure(mine, true);
            mine.RawShareLink = ShareLinkWriter.Write(mine);
            ExtraJson.Set(mine, ExtraJson.UserInsecureKey, "1");
            await db.UpsertProfileAsync(ProfileMapper.FromProxyProfile(mine, "g"));

            for (var i = 0; i < 2; i++)
            {
                await db.ReplaceGroupProfilesAsync("g", [ShareLinkParser.Parse(link)!]);
                var now = ProfileMapper.ToProxyProfile(Assert.Single(await db.ListProfilesAsync("g")));
                Assert.True(ExtraJson.IsInsecure(now));
                Assert.Contains("allowInsecure=1", now.RawShareLink);
                Assert.DoesNotContain("neoray", now.RawShareLink);
            }
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            home.Delete(recursive: true);
        }
    }

    // ── helpers ────────────────────────────────────────────────────────────

    internal static void AssertCoreAccepts(string json, bool singBox)
    {
        var exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Neoray", "bin", singBox ? "sing-box.exe" : "xray.exe");
        if (!File.Exists(exe))
            return; // no core on this machine
        var file = Path.Combine(Path.GetTempPath(), $"neo-check-{Guid.NewGuid():N}.json");
        File.WriteAllText(file, json);
        try
        {
            using var p = Process.Start(new ProcessStartInfo(exe, singBox ? $"check -c \"{file}\"" : $"run -test -c \"{file}\"")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true,
            })!;
            var err = p.StandardError.ReadToEndAsync();
            var output = p.StandardOutput.ReadToEndAsync();
            Assert.True(p.WaitForExit(20000));
            Assert.True(p.ExitCode == 0, output.Result + err.Result);
        }
        finally
        {
            File.Delete(file);
        }
    }
}
