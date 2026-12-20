using System.Diagnostics;
using Neoray.Engine.Models;
using Neoray.Engine.Services;
using Neoray.Protocols.Models;
using Xunit;

namespace Neoray.Engine.Tests;

public class SingBoxConfigIntegrationTests
{
    [Fact]
    public void Build_ForVless_ProducesValidConfigThatSingBoxAccepts()
    {
        var singBoxExe = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Neoray", "bin", "sing-box.exe");
        if (!File.Exists(singBoxExe))
            return; // skip when core not present

        var profile = new ProxyProfile
        {
            Name = "t",
            Type = ProtocolType.VLESS,
            Address = "example.com",
            Port = 443,
            Uuid = "00000000-0000-0000-0000-000000000000",
            Network = "tcp",
            Security = "tls",
            Sni = "example.com",
        };
        var settings = new AppSettings { MixedPort = 20901, HttpPort = 20902, SocksPort = 20903, ClashApiPort = 0 };

        var json = new SingBoxConfigBuilder().Build(profile, settings, routeRules: null, includeTun: false);
        var cfgPath = Path.Combine(Path.GetTempPath(), $"neo-it-{Guid.NewGuid():N}.json");
        File.WriteAllText(cfgPath, json);

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = singBoxExe,
                Arguments = $"run -c \"{cfgPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
            };
            using var p = Process.Start(psi)!;
            // If the config is valid, sing-box stays running. If rejected, it exits immediately with non-zero code.
            var exited = p.WaitForExit(3000);
            if (exited)
            {
                var err = p.StandardError.ReadToEnd();
                Assert.True(p.ExitCode == 0, $"sing-box rejected config (exit={p.ExitCode}): {err}");
            }
            else
            {
                try { p.Kill(entireProcessTree: true); } catch { /* ignore */ }
            }
        }
        finally
        {
            try { File.Delete(cfgPath); } catch { /* ignore */ }
        }
    }

    [Theory]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(false, false, false, true)]
    public void Build_WithOptionalFeatures_PassesSingBoxCheck(bool tun, bool fakeDns, bool mux, bool fragment)
    {
        var singBoxExe = ResolveSingBox();
        if (singBoxExe is null)
            return; // skip when core not present

        var profile = new ProxyProfile
        {
            Name = "t",
            Type = ProtocolType.VLESS,
            Address = "example.com",
            Port = 443,
            Uuid = "00000000-0000-0000-0000-000000000000",
            Network = "tcp",
            Security = "reality",
            Sni = "example.com",
            PublicKey = "3Ov5ZvJZUvUfPeTHiL0dGZLm7mQKLTBIxLXaZQNXWXo",
            ShortId = "0123456789abcdef",
        };

        var settings = new AppSettings
        {
            MixedPort = 20901,
            HttpPort = 20902,
            SocksPort = 20903,
            AllowLan = true,
            InboundUser = "neo",
            InboundPass = "ray",
            FakeDns = fakeDns,
            MuxEnabled = mux,
            FragmentEnabled = fragment,
            ConnectionMode = tun ? ConnectionMode.Tun : ConnectionMode.Proxy,
        };

        var json = new SingBoxConfigBuilder().Build(profile, settings, routeRules: null, includeTun: tun);
        var cfgPath = Path.Combine(Path.GetTempPath(), $"neo-check-{Guid.NewGuid():N}.json");
        File.WriteAllText(cfgPath, json);

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = singBoxExe,
                Arguments = $"check -c \"{cfgPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
            };
            using var p = Process.Start(psi)!;
            var err = p.StandardError.ReadToEnd();
            p.WaitForExit(10000);
            Assert.True(p.ExitCode == 0, $"sing-box check failed (exit={p.ExitCode}): {err}\n{json}");
        }
        finally
        {
            try { File.Delete(cfgPath); } catch { /* ignore */ }
        }
    }

    // WireGuard is an endpoint since sing-box 1.13 (the outbound is gone): proxy and TUN must both pass check.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Build_WireGuard_IsAnEndpointThatSingBoxAccepts(bool tun)
    {
        var profile = Neoray.Protocols.Parsing.VpnConfigParser.ParseWireGuardConf("""
            [Interface]
            PrivateKey = yAnz5TF+lXXJte14tji3zlMNq+hd2rYUIgJBgB3fBmk=
            Address = 10.0.0.2/32, fd00::2/128
            MTU = 1280
            DNS = 1.1.1.1
            [Peer]
            PublicKey = xTIBA5rboUvnH4htodjb6e697QjLERt1NAB4mZqp8Dg=
            PresharedKey = mS0eJnB7v5ZmV2Uh1ZtQ3m6tLwq8D3S3pYb0m9mJm2U=
            AllowedIPs = 0.0.0.0/0, ::/0
            Endpoint = wg.example.com:51820
            PersistentKeepalive = 25
            """, "wg")!;
        var settings = new AppSettings
        {
            MixedPort = 20921, HttpPort = 20922, SocksPort = 20923,
            ConnectionMode = tun ? ConnectionMode.Tun : ConnectionMode.Proxy,
        };
        var json = new SingBoxConfigBuilder().Build(profile, settings, routeRules: null, includeTun: tun);
        var root = System.Text.Json.Nodes.JsonNode.Parse(json)!;
        var wg = root["endpoints"]![0]!;
        Assert.Equal("wireguard", wg["type"]!.GetValue<string>());
        Assert.Equal("proxy", wg["tag"]!.GetValue<string>());
        Assert.Equal(1280, wg["mtu"]!.GetValue<int>());
        Assert.Equal(25, wg["peers"]![0]!["persistent_keepalive_interval"]!.GetValue<int>());
        Assert.DoesNotContain(root["outbounds"]!.AsArray(), o => o!["type"]!.GetValue<string>() == "wireguard");

        var singBoxExe = ResolveSingBox();
        if (singBoxExe is null)
            return;
        var cfgPath = Path.Combine(Path.GetTempPath(), $"neo-wg-{Guid.NewGuid():N}.json");
        File.WriteAllText(cfgPath, json);
        try
        {
            var psi = new ProcessStartInfo(singBoxExe, $"check -c \"{cfgPath}\"")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true,
            };
            using var p = Process.Start(psi)!;
            var err = p.StandardError.ReadToEnd();
            p.WaitForExit(10000);
            Assert.True(p.ExitCode == 0, $"sing-box check failed: {err}\n{json}");
            Assert.DoesNotContain("deprecated", err, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            File.Delete(cfgPath);
        }
    }

    private static string? ResolveSingBox()
    {
        var path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Neoray", "bin", "sing-box.exe");
        return File.Exists(path) ? path : null;
    }

    // sing-box 1.12+ fails every lookup through a DNS server whose detour is the plain direct outbound
    // ("detour to an empty direct outbound makes no sense"); config validation does not catch it.
    [Fact]
    public void Build_LocalDnsServer_HasNoDirectDetour()
    {
        var json = new SingBoxConfigBuilder().Build(WsProfile("h2,http/1.1"), new AppSettings(), routeRules: null, includeTun: false);
        var servers = System.Text.Json.Nodes.JsonNode.Parse(json)!["dns"]!["servers"]!.AsArray();
        foreach (var server in servers)
            Assert.NotEqual("direct", server!["detour"]?.GetValue<string>());
    }

    // WebSocket needs an HTTP/1.1 Upgrade; offering h2 lets the CDN pick it and the upgrade fails with EOF.
    [Fact]
    public void Build_WebSocketOverTls_ForcesHttp11Alpn()
    {
        var json = new SingBoxConfigBuilder().Build(WsProfile("h2,http/1.1,h3"), new AppSettings(), routeRules: null, includeTun: false);
        var alpn = System.Text.Json.Nodes.JsonNode.Parse(json)!["outbounds"]![0]!["tls"]!["alpn"]!.AsArray();
        Assert.Equal(new[] { "http/1.1" }, alpn.Select(a => a!.GetValue<string>()).ToArray());
    }

    // Country rules: TLD always present; rule sets only for files that exist.
    [Fact]
    public void Build_DirectCountries_AddsTldAndExistingRuleSets()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"neo-rs-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllBytes(GeoRuleService.IpFile(dir, "ir"), [(byte)'S', (byte)'R', (byte)'S', 1, 0, 0, 0, 0, 0]);
            var settings = new AppSettings { DirectCountries = ["ir", "ru", "zz"] };
            var json = new SingBoxConfigBuilder { RuleSetDir = dir }.Build(WsProfile(null), settings);
            var route = System.Text.Json.Nodes.JsonNode.Parse(json)!["route"]!;

            var sets = route["rule_set"]!.AsArray().Select(r => r!["tag"]!.GetValue<string>()).ToArray();
            Assert.Equal(new[] { "geoip-ir" }, sets);
            var rules = route["rules"]!.AsArray();
            Assert.Contains(rules, r => r!["domain_suffix"]?.AsArray().Select(x => x!.GetValue<string>()).SequenceEqual(new[] { "ir", "ru" }) == true);
            Assert.Contains(rules, r => r!["rule_set"] is not null && r["outbound"]!.GetValue<string>() == "direct");

            var global = new SingBoxConfigBuilder { RuleSetDir = dir }.Build(WsProfile(null),
                new AppSettings { DirectCountries = ["ir"], RoutingMode = RoutingMode.Global });
            Assert.Null(System.Text.Json.Nodes.JsonNode.Parse(global)!["route"]!["rule_set"]);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    // Real rule sets in %LocalAppData%\Neoray\geo must pass sing-box check (skipped when absent).
    [Fact]
    public void Build_DirectCountries_RealRuleSetsPassSingBoxCheck()
    {
        var singBoxExe = ResolveSingBox();
        var geo = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Neoray", "geo");
        if (singBoxExe is null || !File.Exists(GeoRuleService.IpFile(geo, "ir")))
            return;

        var settings = new AppSettings { MixedPort = 20911, HttpPort = 20912, SocksPort = 20913, DirectCountries = ["ir", "ru", "cn", "tr"] };
        var json = new SingBoxConfigBuilder { RuleSetDir = geo }.Build(WsProfile(null), settings);
        var cfgPath = Path.Combine(Path.GetTempPath(), $"neo-rs-{Guid.NewGuid():N}.json");
        File.WriteAllText(cfgPath, json);
        try
        {
            var psi = new ProcessStartInfo(singBoxExe, $"check -c \"{cfgPath}\"")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true,
            };
            using var p = Process.Start(psi)!;
            var err = p.StandardError.ReadToEnd();
            p.WaitForExit(10000);
            Assert.True(p.ExitCode == 0, $"sing-box check failed: {err}\n{json}");
        }
        finally
        {
            File.Delete(cfgPath);
        }
    }

    private static ProxyProfile WsProfile(string? alpn) => new()
    {
        Name = "ws",
        Type = ProtocolType.VLESS,
        Address = "example.com",
        Port = 443,
        Uuid = "00000000-0000-0000-0000-000000000000",
        Network = "ws",
        Path = "/ws",
        Host = "cdn.example.com",
        Security = "tls",
        Sni = "cdn.example.com",
        Alpn = alpn,
    };
}
