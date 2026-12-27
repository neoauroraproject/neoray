using System.Net;
using System.Text.Json.Nodes;
using Neoray.Engine.Models;
using Neoray.Engine.Services;
using Neoray.Protocols.Parsing;
using Xunit;
using MatchType = Neoray.Engine.Models.MatchType;

namespace Neoray.Engine.Tests;

public sealed class DeviceAndAppRoutingTests
{
    private static readonly DeviceIdentity Device = new(DeviceIdentity.HashId("machine-1"), "Windows", "11_10.0.26100", "Model ۱ X", "0.3.6");

    private static HttpRequestMessage Request(bool send)
    {
        var r = new HttpRequestMessage(HttpMethod.Get, "http://example.com/sub");
        Device.Apply(r, send);
        return r;
    }

    [Fact]
    public void SubscriptionRequest_CarriesTheDevice()
    {
        var h = Request(true).Headers;
        Assert.Equal("Neoray/0.3.6", h.UserAgent.ToString());
        Assert.Equal(Device.Id, h.GetValues("x-hwid").Single());
        Assert.Equal("Windows", h.GetValues("x-device-os").Single());
        Assert.Equal("11_10.0.26100", h.GetValues("x-ver-os").Single());
        Assert.Equal("Model  X", h.GetValues("x-device-model").Single());
    }

    [Fact]
    public void SwitchedOff_OnlyTheAppNameIsSent()
    {
        var h = Request(false).Headers;
        Assert.Equal("Neoray/0.3.6", h.UserAgent.ToString());
        Assert.DoesNotContain(h, x => x.Key.StartsWith("x-", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void DeviceId_IsStableAndHidesTheMachineId()
    {
        Assert.Equal(DeviceIdentity.HashId("ABC"), DeviceIdentity.HashId(" abc "));
        Assert.NotEqual(DeviceIdentity.HashId("abc"), DeviceIdentity.HashId("abd"));
        Assert.Equal(WindowsDevice.Read(), WindowsDevice.Read());
    }

    /// <summary>A real request to a local "panel": the headers arrive, and its device limit is told as such.</summary>
    [Fact]
    public async Task PanelDeviceLimit_KeepsTheServersAndSaysWhy()
    {
        var home = Directory.CreateTempSubdirectory("neoray-hwid");
        using var panel = new HttpListener();
        var port = SpeedTestPort();
        panel.Prefixes.Add($"http://127.0.0.1:{port}/");
        panel.Start();
        var full = false;
        var seen = new List<string?>();
        var serve = Task.Run(async () =>
        {
            for (var i = 0; i < 2; i++)
            {
                var c = await panel.GetContextAsync();
                seen.Add(c.Request.Headers["x-hwid"]);
                seen.Add(c.Request.UserAgent);
                if (full)
                    c.Response.Headers["x-hwid-max-devices-reached"] = "true";
                await c.Response.OutputStream.WriteAsync("ss://YWVzLTI1Ni1nY206cHc=@example.com:8388#SS"u8.ToArray());
                c.Response.Close();
            }
        });
        try
        {
            await using var db = new DatabaseService(new PathsService(home.FullName));
            await using var subs = new SubscriptionService(db) { Device = Device };
            var group = await subs.AddOrUpdateSubscriptionAsync("p", $"http://127.0.0.1:{port}/sub", 0);
            full = true;
            var error = await Assert.ThrowsAsync<SubscriptionDeviceException>(() => subs.RefreshAsync(group.Id));
            await serve.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.Contains("device limit", error.Message);
            Assert.Single(await db.ListProfilesAsync(group.Id));
            Assert.Equal([Device.Id, "Neoray/0.3.6", Device.Id, "Neoray/0.3.6"], seen);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            home.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task SubscriptionThatFailsAtFirst_LeavesNoEmptyGroup()
    {
        var home = Directory.CreateTempSubdirectory("neoray-sub");
        try
        {
            await using var db = new DatabaseService(new PathsService(home.FullName));
            await using var subs = new SubscriptionService(db) { Device = Device };
            var before = (await db.ListGroupsAsync()).Count;
            // Nothing listens on this port.
            var url = $"http://127.0.0.1:{SpeedTestPort()}/sub";
            await Assert.ThrowsAnyAsync<Exception>(() => subs.AddOrUpdateSubscriptionAsync("p", url, 0));
            Assert.Equal(before, (await db.ListGroupsAsync()).Count);

            // One that is already there stays when an update fails.
            var kept = new GroupEntity { Name = "kept", Type = GroupType.Subscription, Url = url };
            await db.UpsertGroupAsync(kept);
            await Assert.ThrowsAnyAsync<Exception>(() => subs.AddOrUpdateSubscriptionAsync("kept", url, 0, kept.Id));
            Assert.NotNull(await db.GetGroupAsync(kept.Id));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            home.Delete(recursive: true);
        }
    }

    private static int SpeedTestPort()
    {
        var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    // ── programs ───────────────────────────────────────────────────────────

    private static string Config(AppRoutingMode apps, RoutingMode mode, params string[] names) =>
        new SingBoxConfigBuilder().Build(ShareLinkParser.Parse("trojan://pw@example.com:443?security=tls#a")!,
            new AppSettings { ClashApiPort = 0, RoutingMode = mode, AppRouting = apps, RoutedApps = [.. names], DirectCountries = ["ir"] },
            [
                new RouteRule { Id = "1", Pattern = "site.com", MatchType = MatchType.Suffix, Action = RuleAction.Proxy, Enabled = true, SortOrder = 0 },
                new RouteRule { Id = "2", Pattern = "ads.com", MatchType = MatchType.Suffix, Action = RuleAction.Block, Enabled = true, SortOrder = 1 },
            ], includeTun: true);

    private static List<JsonNode?> Rules(string json) => [.. JsonNode.Parse(json)!["route"]!["rules"]!.AsArray()];
    private static int AppRule(List<JsonNode?> rules) => rules.FindIndex(r => r!["process_path_regex"] is not null);

    [Fact]
    public void SkippedPrograms_GoDirect_BeforeSiteRules_ButBlockingStillCounts()
    {
        var json = Config(AppRoutingMode.Skip, RoutingMode.Smart, @"C:\Apps\Telegram.exe", "a+b.exe");
        var rules = Rules(json);
        var app = AppRule(rules);
        Assert.Equal("direct", (string?)rules[app]!["outbound"]);
        Assert.Null(rules[app]!["invert"]);
        Assert.Contains("ads.com", rules[app - 1]!.ToJsonString());
        Assert.Contains("site.com", rules[app + 1]!.ToJsonString());

        var regex = rules[app]!["process_path_regex"]!.AsArray().Select(x => (string)x!).ToList();
        Assert.Matches(regex[0], @"C:\Users\x\Telegram Desktop\telegram.EXE");
        Assert.DoesNotMatch(regex[0], @"C:\x\nottelegram.exe");
        Assert.Matches(regex[1], @"D:\a+b.exe");
        JsonConfigTests.AssertCoreAccepts(json, singBox: true);
    }

    [Fact]
    public void OnlyThesePrograms_SendsTheRestDirect_AndKeepsNeorayInside()
    {
        var json = Config(AppRoutingMode.Only, RoutingMode.Global, "chrome.exe");
        var rules = Rules(json);
        var rule = rules[AppRule(rules)]!;
        Assert.True((bool)rule["invert"]!);
        Assert.Equal("direct", (string?)rule["outbound"]);
        Assert.Contains("neoray", rule.ToJsonString());
        JsonConfigTests.AssertCoreAccepts(json, singBox: true);
    }

    [Theory]
    [InlineData(AppRoutingMode.Skip, "exclude_package", "a.b")]
    [InlineData(AppRoutingMode.Only, "include_package", "a.b,dev.neoproject.neoray")]
    [InlineData(AppRoutingMode.Off, null, "")]
    public void AndroidPackages_GoOnTheTunnel_AndNeorayStaysInside(AppRoutingMode mode, string? field, string expected)
    {
        var json = new SingBoxConfigBuilder().Build(ShareLinkParser.Parse("trojan://pw@example.com:443?security=tls#a")!,
            new AppSettings { ClashApiPort = 0, AppRouting = mode, RoutedPackages = ["a.b", "dev.neoproject.neoray", " "] }, includeTun: true);
        var tun = JsonNode.Parse(json)!["inbounds"]!.AsArray().Single(i => (string?)i!["type"] == "tun")!;
        foreach (var name in new[] { "include_package", "exclude_package" })
            Assert.Equal(name == field ? expected : null, tun[name] is { } a ? string.Join(',', a.AsArray().Select(x => (string)x!)) : null);
        Assert.Equal(-1, AppRule(Rules(json)));
        JsonConfigTests.AssertCoreAccepts(json, singBox: true);
    }

    [Theory]
    [InlineData(AppRoutingMode.Off, RoutingMode.Smart, "chrome.exe")]
    [InlineData(AppRoutingMode.Only, RoutingMode.Smart, "")]
    [InlineData(AppRoutingMode.Only, RoutingMode.Direct, "chrome.exe")]
    public void NothingChosen_ChangesNothing(AppRoutingMode apps, RoutingMode mode, string name) =>
        Assert.Equal(-1, AppRule(Rules(Config(apps, mode, name))));
}
