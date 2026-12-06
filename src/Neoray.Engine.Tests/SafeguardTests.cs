using System.Buffers.Binary;
using System.Net;
using System.Runtime.InteropServices;
using Neoray.Engine.Safeguard;
using Xunit;

namespace Neoray.Engine.Tests;

public class SafeguardTests
{
    [Fact]
    public void WfpStructs_MatchNativeX64Layout()
    {
        Assert.Equal(16, Marshal.SizeOf<WfpNative.FWP_VALUE0>());
        Assert.Equal(40, Marshal.SizeOf<WfpNative.FWPM_FILTER_CONDITION0>());
        Assert.Equal(20, Marshal.SizeOf<WfpNative.FWPM_ACTION0>());
        Assert.Equal(72, Marshal.SizeOf<WfpNative.FWPM_SESSION0>());
        Assert.Equal(72, Marshal.SizeOf<WfpNative.FWPM_SUBLAYER0>());
        Assert.Equal(200, Marshal.SizeOf<WfpNative.FWPM_FILTER0>());
        Assert.Equal(152, (int)Marshal.OffsetOf<WfpNative.FWPM_FILTER0>(nameof(WfpNative.FWPM_FILTER0.context0)));
        Assert.Equal(184, (int)Marshal.OffsetOf<WfpNative.FWPM_FILTER0>(nameof(WfpNative.FWPM_FILTER0.effectiveWeight)));
    }

    [Fact]
    public void Parsers_ReadEachProvider()
    {
        var cf = GeoLocator.ParseCloudflareTrace("fl=1\nh=www.cloudflare.com\nip=203.0.113.7\nts=1\nloc=DE\ncolo=FRA\n");
        Assert.Equal(("203.0.113.7", "DE"), (cf.Ip, cf.CountryCode));

        var ipApi = GeoLocator.ParseIpApi("""{"status":"success","country":"Germany","countryCode":"DE","regionName":"Hesse","city":"Frankfurt am Main","timezone":"Europe/Berlin","isp":"Hetzner","query":"203.0.113.7"}""");
        Assert.Equal("Europe/Berlin", ipApi.TimeZone);
        Assert.True(ipApi.Success);

        var who = GeoLocator.ParseIpWhoIs("""{"ip":"203.0.113.7","success":true,"country":"Germany","country_code":"DE","city":"Frankfurt","timezone":{"id":"Europe/Berlin"},"connection":{"isp":"Hetzner"}}""");
        Assert.Equal(("DE", "Europe/Berlin", "Hetzner"), (who.CountryCode, who.TimeZone, who.Isp));

        var info = GeoLocator.ParseIpInfo("""{"ip":"203.0.113.7","city":"Frankfurt","country":"DE","timezone":"Europe/Berlin","org":"AS24940 Hetzner"}""");
        Assert.Equal("DE", info.CountryCode);

        var co = GeoLocator.ParseIpApiCo("""{"error":true,"reason":"RateLimited"}""");
        Assert.False(co.Success);

        Assert.False(GeoLocator.ParseIpApi("""{"status":"fail","message":"reserved range"}""").Success);
    }

    [Fact]
    public void Consensus_TakesMajorityAndReportsConfidence()
    {
        GeoSample S(string p, string cc, string? tz = null, string? city = null) =>
            new(p, "203.0.113.7", cc, null, city, null, tz, null, null);

        var verdict = GeoLocator.Consensus(
        [
            S("a", "DE", "Europe/Berlin", "Frankfurt"),
            S("b", "DE", "Europe/Berlin", "Frankfurt"),
            S("c", "NL", "Europe/Amsterdam", "Amsterdam"),
            S("d", "DE"),
            new("e", null, null, null, null, null, null, null, "timeout"),
        ]);

        Assert.Equal("DE", verdict.CountryCode);
        Assert.Equal("Europe/Berlin", verdict.TimeZone);
        Assert.Equal("Frankfurt", verdict.City);
        Assert.Equal(4, verdict.Responded);
        Assert.Equal(0.75, verdict.Confidence, 3);

        Assert.False(GeoLocator.Consensus([new("x", null, null, null, null, null, null, null, "err")]).Success);
    }

    [Fact]
    public void Stun_ParsesXorMappedAddress()
    {
        var request = LeakTester.BuildStunRequest(out var tx);
        Assert.Equal(20, request.Length);

        // Binding success with XOR-MAPPED-ADDRESS for 198.51.100.23:40000
        var resp = new byte[32];
        BinaryPrimitives.WriteUInt16BigEndian(resp, 0x0101);
        BinaryPrimitives.WriteUInt16BigEndian(resp.AsSpan(2), 12);
        BinaryPrimitives.WriteUInt32BigEndian(resp.AsSpan(4), 0x2112A442);
        tx.CopyTo(resp, 8);
        BinaryPrimitives.WriteUInt16BigEndian(resp.AsSpan(20), 0x0020);
        BinaryPrimitives.WriteUInt16BigEndian(resp.AsSpan(22), 8);
        resp[25] = 0x01;
        BinaryPrimitives.WriteUInt16BigEndian(resp.AsSpan(26), (ushort)(40000 ^ 0x2112));
        byte[] ip = [198, 51, 100, 23];
        byte[] cookie = [0x21, 0x12, 0xA4, 0x42];
        for (var i = 0; i < 4; i++)
            resp[28 + i] = (byte)(ip[i] ^ cookie[i]);

        Assert.Equal(IPAddress.Parse("198.51.100.23"), LeakTester.ParseStunResponse(resp, tx));
        Assert.Null(LeakTester.ParseStunResponse(resp, new byte[12])); // wrong transaction id
    }

    [Fact]
    public void ExitChecks_FlagRealIpAndIranExit()
    {
        var home = Verdict("5.160.0.1", "IR");

        var same = new List<SafeguardCheck>();
        SafeguardService.AddExitChecks(same, Verdict("5.160.0.1", "IR"), home);
        Assert.Equal(CheckStatus.Fail, same.Single(c => c.Id == "exit-ip").Status);
        Assert.Equal(CheckStatus.Fail, same.Single(c => c.Id == "exit-country").Status);

        var good = new List<SafeguardCheck>();
        SafeguardService.AddExitChecks(good, Verdict("203.0.113.7", "DE"), home);
        Assert.All(good, c => Assert.Equal(CheckStatus.Pass, c.Status));
        Assert.Equal(100, SafeguardReport.ComputeScore(good));
    }

    [Fact]
    public void Stun_AndDns_Evaluation()
    {
        var home = Verdict("5.160.0.1", "IR");
        var exit = Verdict("203.0.113.7", "DE");

        Assert.Equal(CheckStatus.Fail, SafeguardService.EvaluateStun(IPAddress.Parse("5.160.0.1"), exit, home, tun: false).Status);
        Assert.Equal(CheckStatus.Pass, SafeguardService.EvaluateStun(IPAddress.Parse("203.0.113.7"), exit, home, tun: true).Status);
        Assert.Equal(CheckStatus.Pass, SafeguardService.EvaluateStun(null, exit, home, tun: true).Status);

        var leak = new LeakTester.DnsLeakResult(true, [("2.188.21.1", "IR", "TCI")], null);
        Assert.Equal(CheckStatus.Fail, SafeguardService.EvaluateDns(leak, home, tun: true).Status);
        var clean = new LeakTester.DnsLeakResult(true, [("162.158.1.1", "DE", "Cloudflare")], null);
        Assert.Equal(CheckStatus.Pass, SafeguardService.EvaluateDns(clean, home, tun: true).Status);

        var parsed = LeakTester.ParseBashWs("""[{"ip":"203.0.113.7","country":"DE","type":"ip"},{"ip":"162.158.1.1","country":"de","asn":"Cloudflare","type":"dns"},{"type":"conclusion","ip":"","country":""}]""");
        Assert.Single(parsed);
        Assert.Equal("DE", parsed[0].CountryCode);
    }

    [Fact]
    public void TimeZone_IanaMapsToWindows()
    {
        if (!OperatingSystem.IsWindows())
            return;
        Assert.Equal("W. Europe Standard Time", SystemGeoSync.ToWindowsTimeZone("Europe/Berlin"));
        Assert.Equal("Iran Standard Time", SystemGeoSync.ToWindowsTimeZone("Asia/Tehran"));
        Assert.Null(SystemGeoSync.ToWindowsTimeZone("Not/AZone"));
    }

    [Fact]
    public void Journal_KeepsFirstOriginalValue()
    {
        var path = Path.Combine(Path.GetTempPath(), $"neo-journal-{Guid.NewGuid():N}.json");
        var journal = new SafeguardJournal(path);
        try
        {
            journal.Update(j => j.OriginalTimeZoneId ??= "Iran Standard Time");
            journal.Update(j => j.OriginalTimeZoneId ??= "W. Europe Standard Time");
            Assert.Equal("Iran Standard Time", journal.Load().OriginalTimeZoneId);
            journal.Clear();
            Assert.True(journal.Load().IsEmpty);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static GeoVerdict Verdict(string ip, string cc) =>
        new(ip, cc, null, null, null, null, 1, 3, []);
}
