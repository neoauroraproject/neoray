using Neoray.Engine.Services;
using Xunit;

namespace Neoray.Engine.Tests;

public class SubscriptionUsageTests
{
    [Fact]
    public void Parses_standard_userinfo_header()
    {
        var info = SubscriptionUserInfo.TryParse("upload=1073741824; download=3221225472; total=53687091200; expire=1798675200");
        Assert.NotNull(info);
        Assert.Equal(1073741824, info!.Upload);
        Assert.Equal(3221225472, info.Download);
        Assert.Equal(4294967296, info.Used);
        Assert.Equal(53687091200 - 4294967296, info.Remaining);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1798675200), info.Expire);
    }

    [Fact]
    public void Zero_total_and_expire_mean_unlimited()
    {
        var info = SubscriptionUserInfo.TryParse("upload=5;download=10;total=0;expire=0");
        Assert.NotNull(info);
        Assert.False(info!.HasDataLimit);
        Assert.Null(info.Expire);
        Assert.Equal(0, info.Remaining);
    }

    [Fact]
    public void Accepts_floats_milliseconds_and_overuse()
    {
        var info = SubscriptionUserInfo.TryParse("upload=1.5e3, download=500, total=1000, expire=1798675200000");
        Assert.NotNull(info);
        Assert.Equal(1500, info!.Upload);
        Assert.Equal(0, info.Remaining); // used more than the plan: never negative
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1798675200), info.Expire);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("garbage")]
    public void Missing_header_gives_null(string? header) => Assert.Null(SubscriptionUserInfo.TryParse(header));

    [Fact]
    public void Decodes_base64_profile_title()
    {
        var b64 = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("سرویس من"));
        Assert.Equal("سرویس من", SubscriptionHeaders.DecodeTitle("base64:" + b64));
        Assert.Equal("Plain", SubscriptionHeaders.DecodeTitle("Plain"));
    }

    [Fact]
    public void Only_web_links_are_kept()
    {
        Assert.NotNull(SubscriptionHeaders.SafeUrl("https://panel.example.com/sub/abc"));
        Assert.Null(SubscriptionHeaders.SafeUrl("javascript:alert(1)"));
        Assert.Null(SubscriptionHeaders.SafeUrl("file:///C:/x"));
    }

    [Fact]
    public async Task Daily_traffic_adds_up_and_cascades_with_group()
    {
        var root = Path.Combine(Path.GetTempPath(), "neoray-usage-" + Guid.NewGuid().ToString("N"));
        try
        {
            await using var db = new DatabaseService(new PathsService(root));
            await db.InitializeAsync();
            var g = new Neoray.Engine.Models.GroupEntity { Name = "Sub", Type = Neoray.Engine.Models.GroupType.Subscription, Url = "https://x" };
            await db.UpsertGroupAsync(g);
            var day = new DateOnly(2026, 12, 1);
            await db.AddDailyTrafficAsync([new DailyTraffic(g.Id, "vless|a|443", "A", day, 10, 20)]);
            await db.AddDailyTrafficAsync([new DailyTraffic(g.Id, "vless|a|443", "A", day, 5, 5)]);
            await db.AddUsageSnapshotAsync(g.Id, new SubscriptionUserInfo(1, 2, 100, null));

            var rows = await db.ListDailyTrafficAsync(g.Id, day.AddDays(-1));
            Assert.Single(rows);
            Assert.Equal(15, rows[0].Up);
            Assert.Equal(25, rows[0].Down);
            Assert.True((await db.GetLatestUsageAsync()).ContainsKey(g.Id));

            await db.DeleteGroupAsync(g.Id);
            Assert.Empty(await db.ListDailyTrafficAsync(null, day.AddDays(-1)));
            Assert.Empty(await db.GetLatestUsageAsync());

            // Rows for a group that no longer exists are dropped, not an error.
            await db.AddDailyTrafficAsync([new DailyTraffic(g.Id, "k", "A", day, 1, 1)]);
            await db.AddUsageSnapshotAsync(g.Id, new SubscriptionUserInfo(1, 2, 100, null));
            Assert.Empty(await db.ListDailyTrafficAsync(null, day.AddDays(-1)));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(root, true); } catch { /* temp */ }
        }
    }
}
