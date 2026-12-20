using System.Text.Json.Nodes;
using Neoray.Engine.Carriers;
using Neoray.Engine.Models;
using Neoray.Engine.Services;
using Neoray.Protocols.Models;
using Neoray.Protocols.Parsing;
using Xunit;

namespace Neoray.Engine.Tests;

public class ClassicVpnTests
{
    private const string Ovpn = """
        client
        dev tun
        proto udp
        remote vpn.example.org 1195
        resolv-retry infinite
        nobind
        redirect-gateway def1
        dhcp-option DNS 10.8.0.1
        block-outside-dns
        auth-user-pass
        script-security 2
        up /etc/up.sh
        cipher AES-256-GCM
        <ca>
        -----BEGIN CERTIFICATE-----
        remote evil.example 1 udp
        MIIBfake
        -----END CERTIFICATE-----
        </ca>
        """;

    private const string WgConf = """
        # Name = Frankfurt WG
        [Interface]
        PrivateKey = cGxhY2Vob2xkZXJwcml2YXRla2V5MTIzNDU2Nzg5MDE=
        Address = 10.66.0.2/32, fd00::2/128
        DNS = 1.1.1.1
        MTU = 1380

        [Peer]
        PublicKey = cGxhY2Vob2xkZXJwdWJsaWNrZXkxMjM0NTY3ODkwMTI=
        PresharedKey = cHNrcHNrcHNrcHNrcHNrcHNrcHNrcHNrcHNrcHNrcHM=
        AllowedIPs = 0.0.0.0/0, ::/0
        Endpoint = wg.example.org:51820
        PersistentKeepalive = 25
        """;

    [Fact]
    public void OpenVpn_config_becomes_one_server()
    {
        var p = VpnConfigParser.ParseConfigFile(Ovpn, "Office")!;

        Assert.Equal(ProtocolType.OpenVPN, p.Type);
        Assert.Equal("Office", p.Name);
        Assert.Equal("vpn.example.org", p.Address);
        Assert.Equal(1195, p.Port);
        Assert.Equal("udp", p.Network);
        Assert.Contains("BEGIN CERTIFICATE", VpnConfigParser.OpenVpnConfigOf(p));
    }

    [Fact]
    public void OpenVpn_link_round_trips_the_whole_config()
    {
        var p = VpnConfigParser.ParseOpenVpnConfig(Ovpn, "Office", "alice", "p@ss:w'rd")!;
        var link = ShareLinkWriter.Write(p)!;

        Assert.StartsWith("openvpn://alice:", link);
        Assert.DoesNotContain("BEGIN CERTIFICATE", link); // compressed, not plain text

        var back = ShareLinkParser.Parse(link)!;
        Assert.Equal(ProtocolType.OpenVPN, back.Type);
        Assert.Equal("alice", back.Username);
        Assert.Equal("p@ss:w'rd", back.Password);
        Assert.Equal("Office", back.Name);
        Assert.Equal(1195, back.Port);
        Assert.Equal(VpnConfigParser.OpenVpnConfigOf(p), VpnConfigParser.OpenVpnConfigOf(back));
    }

    [Fact]
    public void Pasted_or_fetched_ovpn_text_imports()
    {
        Assert.Single(SubscriptionBodyParser.Parse(Ovpn));
        Assert.Equal(ProtocolType.WireGuard, SubscriptionBodyParser.Parse(WgConf).Single().Type);
    }

    [Fact]
    public void WireGuard_conf_maps_every_field()
    {
        var p = VpnConfigParser.ParseConfigFile(WgConf)!;

        Assert.Equal(ProtocolType.WireGuard, p.Type);
        Assert.Equal("Frankfurt WG", p.Name);
        Assert.Equal("wg.example.org", p.Address);
        Assert.Equal(51820, p.Port);
        Assert.Equal("cGxhY2Vob2xkZXJwcml2YXRla2V5MTIzNDU2Nzg5MDE=", p.Password);
        Assert.Equal("cGxhY2Vob2xkZXJwdWJsaWNrZXkxMjM0NTY3ODkwMTI=", p.PublicKey);
        Assert.Equal("10.66.0.2/32,fd00::2/128", ProfileExtras.Get(p, "address"));
        Assert.Equal("1380", ProfileExtras.Get(p, "mtu"));
        Assert.Equal("25", ProfileExtras.Get(p, "keepalive"));
        Assert.NotNull(ProfileExtras.Get(p, "presharedkey"));
    }

    [Theory]
    [InlineData("l2tp://bob:secret@l2tp.example.org?psk=shared#Home", ProtocolType.L2TP, 1701, "shared")]
    [InlineData("ikev2://bob:secret@ike.example.org#Work", ProtocolType.IKEv2, 500, null)]
    [InlineData("sstp://bob:secret@sstp.example.org:8443#Alt", ProtocolType.SSTP, 8443, null)]
    [InlineData("pptp://bob:secret@pptp.example.org#Old", ProtocolType.PPTP, 1723, null)]
    public void Windows_vpn_links_round_trip(string link, ProtocolType type, int port, string? psk)
    {
        var p = ShareLinkParser.Parse(link)!;

        Assert.Equal(type, p.Type);
        Assert.Equal("bob", p.Username);
        Assert.Equal("secret", p.Password);
        Assert.Equal(port, p.Port);
        Assert.Equal(psk, VpnConfigParser.PskOf(p));
        Assert.Equal(link, ShareLinkWriter.Write(p));
    }

    [Fact]
    public void Classic_vpns_run_under_sing_box()
    {
        var selector = new CoreSelector();
        foreach (var type in new[] { ProtocolType.OpenVPN, ProtocolType.L2TP, ProtocolType.IKEv2, ProtocolType.SSTP, ProtocolType.PPTP })
            Assert.Equal(CoreKind.SingBox, selector.Select(new ProxyProfile { Type = type }, new AppSettings { CorePreference = CoreKind.Xray }));
    }

    [Fact]
    public void OpenVpn_config_loses_route_dns_and_script_takeovers()
    {
        var p = VpnConfigParser.ParseConfigFile(Ovpn)!;
        var prepared = OpenVpnCarrier.PrepareConfig(VpnConfigParser.OpenVpnConfigOf(p)!, p);
        var options = prepared.Split('\n').Select(l => l.Trim().Split(' ')[0]).ToHashSet();

        foreach (var gone in new[] { "redirect-gateway", "dhcp-option", "block-outside-dns", "auth-user-pass", "script-security", "up" })
            Assert.DoesNotContain(gone, options);
        Assert.Contains("remote vpn.example.org 1195", prepared);
        Assert.Contains("cipher AES-256-GCM", prepared);
        Assert.Contains("remote evil.example 1 udp", prepared); // inside <ca>: certificate data, untouched
    }

    [Fact]
    public void Edited_server_replaces_the_files_remote()
    {
        var p = VpnConfigParser.ParseConfigFile(Ovpn)!;
        p.Address = "10.1.2.3";
        p.Port = 443;
        var prepared = OpenVpnCarrier.PrepareConfig(VpnConfigParser.OpenVpnConfigOf(p)!, p);

        Assert.DoesNotContain("remote vpn.example.org", prepared);
        Assert.Contains("remote 10.1.2.3 443", prepared);
    }

    // Shaped like panel exports that list each server in its own <connection> block.
    private const string MultiOvpn = """
        client
        dev tun
        remote-random
        <connection>
        remote multi.example.net 6947 udp
        </connection>
        <connection>
        remote multi.example.net 3245 tcp-client
        </connection>
        <connection>
        remote multi.example.net 3594 udp
        </connection>
        cipher AES-128-GCM
        <ca>
        -----BEGIN CERTIFICATE-----
        remote not.an.option 1
        -----END CERTIFICATE-----
        </ca>
        """;

    [Fact]
    public void OpenVpn_servers_inside_connection_blocks_import()
    {
        Assert.True(VpnConfigParser.LooksLikeOpenVpnConfig(MultiOvpn));
        var p = VpnConfigParser.ParseConfigFile(MultiOvpn, "multi")!;
        Assert.Equal(ProtocolType.OpenVPN, p.Type);
        Assert.Equal("multi.example.net", p.Address);
        Assert.Equal(6947, p.Port);
        Assert.Equal("udp", p.Network);
        Assert.Equal(3, JsonNode.Parse(p.ExtraJson!)!["remotes"]!.GetValue<int>());
    }

    [Fact]
    public void Connection_blocks_are_kept_unless_the_server_was_edited()
    {
        var p = VpnConfigParser.ParseConfigFile(MultiOvpn, "multi")!;
        var kept = OpenVpnCarrier.PrepareConfig(VpnConfigParser.OpenVpnConfigOf(p)!, p);
        Assert.Equal(3, kept.Split('\n').Count(l => l.Trim() == "<connection>"));
        Assert.Contains("remote multi.example.net 3245 tcp-client", kept);

        p.Address = "edited.example.net";
        p.Port = 443;
        p.Network = "tcp";
        var edited = OpenVpnCarrier.PrepareConfig(VpnConfigParser.OpenVpnConfigOf(p)!, p);
        Assert.DoesNotContain("<connection>", edited);
        Assert.DoesNotContain("multi.example.net", edited);
        Assert.Contains("remote edited.example.net 443 tcp-client", edited);
        Assert.Contains("<ca>", edited);
    }

    [Fact]
    public void Ras_errors_name_the_real_failure()
    {
        Assert.Contains("already be connected", WindowsVpnCarrier.ExplainRasError(720, ""));
        var other = WindowsVpnCarrier.ExplainRasError(999, "Connecting to Neoray VPN...\nRemote Access error 999 - Something.\n");
        Assert.Contains("Remote Access error 999", other);
    }

    [Fact]
    public void Windows_vpn_script_quotes_every_value()
    {
        var p = ShareLinkParser.Parse("l2tp://bob:S3cretPass@host.example?psk=it%27s%3Bcalc#n")!;
        var script = WindowsVpnCarrier.BuildEntryScript(p);

        Assert.Contains("$p.L2tpPsk = 'it''s;calc'", script);
        Assert.Contains("TunnelType = 'L2tp'", script);
        Assert.Contains("SplitTunneling = $true", script);
        Assert.DoesNotContain("S3cretPass", script); // the password goes only to rasdial, never into Windows' settings
    }

    [Fact]
    public void L2tp_ipsec_options_round_trip_and_reach_windows()
    {
        const string link = "l2tp://bob:pw@vpn.example.org?psk=k3y&auth=chap&enc=required#Office";
        var p = ShareLinkParser.Parse(link)!;

        Assert.Equal("k3y", VpnConfigParser.PskOf(p));
        Assert.Equal("chap", VpnConfigParser.PppAuthOf(p));
        Assert.Equal("required", VpnConfigParser.EncryptionOf(p));
        Assert.Equal(link, ShareLinkWriter.Write(p));

        var script = WindowsVpnCarrier.BuildEntryScript(p);
        Assert.Contains("AuthenticationMethod = 'Chap'", script);
        // MPPE needs MS-CHAP v2 keys: Windows refuses CHAP with encryption required, so it is relaxed.
        Assert.Contains("EncryptionLevel = 'Optional'", script);
        Assert.Contains("$p.L2tpPsk = 'k3y'", script);
    }

    [Fact]
    public void L2tp_defaults_stay_out_of_the_link()
    {
        var p = ShareLinkParser.Parse("l2tp://bob:pw@vpn.example.org?auth=MS-CHAPv2&enc=optional#x")!;
        Assert.Equal("l2tp://bob:pw@vpn.example.org#x", ShareLinkWriter.Write(p));

        var script = WindowsVpnCarrier.BuildEntryScript(p);
        Assert.Contains("AuthenticationMethod = 'MSChapv2'", script);
        Assert.Contains("EncryptionLevel = 'Optional'", script);
        Assert.DoesNotContain("L2tpPsk", script); // no key: IPsec signs in with a certificate

        var sstp = ShareLinkParser.Parse("sstp://bob:pw@s.example.org?enc=maximum#s")!;
        Assert.Contains("EncryptionLevel = 'Maximum'", WindowsVpnCarrier.BuildEntryScript(sstp));
        Assert.Equal("sstp://bob:pw@s.example.org?enc=maximum#s", ShareLinkWriter.Write(sstp));
    }

    [Fact]
    public void L2tp_errors_point_at_ipsec()
    {
        Assert.Contains("IPsec", WindowsVpnCarrier.ExplainRasError(789, "", ProtocolType.L2TP));
        Assert.Contains("sign-in method", WindowsVpnCarrier.ExplainRasError(919, "", ProtocolType.SSTP));
        Assert.Contains("certificate", WindowsVpnCarrier.ExplainRasError(13806, "", ProtocolType.IKEv2));
    }

    [Theory]
    [InlineData("client\nremote a 1194\nauth-user-pass\n", true)]
    [InlineData("client\nremote a 1194\nauth-user-pass login.txt\n", true)]
    [InlineData("client\nremote a 1194\nauth-user-pass\n<auth-user-pass>\nbob\npw\n</auth-user-pass>\n", false)]
    [InlineData("client\nremote a 1194\n# auth-user-pass\n", false)]
    public void OpenVpn_knows_when_the_file_wants_a_login(string config, bool needs)
    {
        Assert.Equal(needs, OpenVpnCarrier.NeedsLogin(config));
    }

    [Fact]
    public void Sing_box_sends_proxy_traffic_through_the_tunnel_adapter()
    {
        var p = ShareLinkParser.Parse("l2tp://bob:secret@l2tp.example.org?psk=k#Home")!;
        var json = new SingBoxConfigBuilder().Build(p, new AppSettings(), includeTun: true,
            carrier: new CarrierHop("Neoray VPN", null, ["203.0.113.7"]));
        var root = JsonNode.Parse(json)!.AsObject();

        var proxy = root["outbounds"]!.AsArray().First(o => (string?)o!["tag"] == "proxy")!;
        Assert.Equal("direct", (string?)proxy["type"]);
        Assert.Equal("Neoray VPN", (string?)proxy["bind_interface"]);

        var tun = root["inbounds"]!.AsArray().First(o => (string?)o!["type"] == "tun")!;
        Assert.Contains("203.0.113.7/32", tun["route_exclude_address"]!.AsArray().Select(n => (string?)n));

        var rules = root["route"]!["rules"]!.AsArray();
        Assert.Contains(rules, r => r!["ip_cidr"]?.AsArray().Any(n => (string?)n == "203.0.113.7/32") == true
                                    && (string?)r["outbound"] == "direct");
    }

    [Fact]
    public void OpenVpn_process_is_kept_out_of_the_tunnel()
    {
        var p = VpnConfigParser.ParseConfigFile(Ovpn)!;
        var json = new SingBoxConfigBuilder().Build(p, new AppSettings(), includeTun: true,
            carrier: new CarrierHop("OpenVPN Data Channel Offload", "openvpn.exe", ["198.51.100.4"]));
        var rules = JsonNode.Parse(json)!["route"]!["rules"]!.AsArray();

        Assert.Contains(rules, r => r!["process_name"]?.AsArray().Any(n => (string?)n == "openvpn.exe") == true);
    }
}
