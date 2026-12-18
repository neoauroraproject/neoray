using Neoray.Engine.Branding;
using Neoray.Engine.Locking;
using Neoray.Engine.Models;
using Neoray.Engine.Services;
using Xunit;

namespace Neoray.Engine.Tests;

public class ServiceCatalogTests
{
    private static readonly ServiceCatalog Catalog = new(new[]
    {
        new ServiceProvider
        {
            Id = "hmray", Name = "HMRay", CodePrefix = "HM",
            SubscriptionBases = new[] { "https://panel.example.net", "https://backup.example.org/" },
        },
    });

    [Theory]
    [InlineData("hmray://abc123XYZ")]
    [InlineData("hmray://sub/abc123XYZ")]
    [InlineData("HMRAY://abc123XYZ/")]
    [InlineData("neoray://service/hmray/abc123XYZ")]
    [InlineData("HM-abc123XYZ")]
    [InlineData("hm-abc123XYZ")]
    [InlineData("https://panel.example.net/s/abc123XYZ")]
    [InlineData("  https://backup.example.org/s/abc123XYZ  ")]
    public void Recognises_every_code_form(string text)
    {
        Assert.True(Catalog.TryParse(text, out var code));
        Assert.Equal("hmray", code.Provider.Id);
        Assert.Equal("abc123XYZ", code.Token);
    }

    [Theory]
    [InlineData("abc123XYZ")]                               // bare: only in the code field
    [InlineData("https://other.example.com/s/abc123XYZ")]   // someone else's panel
    [InlineData("vless://uuid@host:443")]
    [InlineData("hmray://a b")]
    [InlineData("hmray://x")]                              // too short
    [InlineData("HM-abc\nHM-def")]
    public void Ignores_what_is_not_a_code(string text)
    {
        Assert.False(Catalog.TryParse(text, out _));
    }

    [Fact]
    public void Bare_code_works_in_the_code_field()
    {
        Assert.True(Catalog.TryParse("abc123XYZ", out var code, allowBare: true));
        Assert.Equal("abc123XYZ", code.Token);
    }

    [Fact]
    public void Builds_one_url_per_panel_in_order()
    {
        Catalog.TryParse("HM-abc123XYZ", out var code);

        Assert.Equal(new[]
        {
            "https://panel.example.net/s/abc123XYZ",
            "https://backup.example.org/s/abc123XYZ",
        }, code.Provider.SubscriptionUrls(code.Token));
    }

    [Fact]
    public void Built_in_hmray_needs_its_panel_address_before_bare_codes_work()
    {
        var builtIn = new ServiceCatalog(ServiceCatalog.BuiltIn);

        Assert.Null(builtIn.Default);
        Assert.False(builtIn.TryParse("abc123XYZ", out _, allowBare: true));
        Assert.True(builtIn.TryParse("hmray://abc123XYZ", out var code)); // recognised, then explained
        Assert.Empty(code.Provider.SubscriptionUrls(code.Token));
    }

    [Fact]
    public void Services_json_replaces_the_built_in_list()
    {
        var dir = Path.Combine(Path.GetTempPath(), "neoray-svc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "services.json"), """
                // white-label build
                [ { "id": "acme", "name": "Acme VPN", "codePrefix": "AC",
                    "subscriptionBases": ["https://sub.acme.example"] } ]
                """);
            var catalog = ServiceCatalog.Load(dir);

            Assert.Equal("Acme VPN", catalog.Default!.Name);
            Assert.True(catalog.TryParse("AC-token123", out var code));
            Assert.Equal("https://sub.acme.example/s/token123", code.Provider.SubscriptionUrls(code.Token).Single());
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Lock_provider_tags_round_trip()
    {
        var when = DateTimeOffset.FromUnixTimeSeconds(1_900_000_000);

        Assert.Equal(when, LockPolicy.ExpiryOf(LockPolicy.ProviderFor(when)));
        Assert.Null(LockPolicy.ExpiryOf(LockPolicy.ProviderFor(null)));
        Assert.True(LockPolicy.IsLock(LockPolicy.ProviderFor(null)));
        Assert.False(LockPolicy.IsLock("hmray"));
    }

    [Fact]
    public async Task Database_keeps_server_details_encrypted_on_disk()
    {
        if (!OperatingSystem.IsWindows()) return;
        var home = Path.Combine(Path.GetTempPath(), "neoray-db-" + Guid.NewGuid().ToString("N"));
        try
        {
            var paths = new PathsService(home);
            var db = new DatabaseService(paths);
            var groups = await db.ListGroupsAsync();
            await db.UpsertProfileAsync(new ProfileEntity
            {
                GroupId = groups[0].Id, Name = "Test", Address = "secret.example.org", Port = 443,
                ProfileJson = "{\"uuid\":\"11111111-2222\"}", RawShareLink = "vless://11111111-2222@secret.example.org:443",
            });

            var back = (await db.ListProfilesAsync()).Single();
            Assert.Equal("secret.example.org", back.Address);
            Assert.Contains("11111111-2222", back.ProfileJson);
            await db.MarkServiceGroupAsync(groups[0].Id, "hmray");
            Assert.Equal("hmray", (await db.GetServiceGroupsAsync())[groups[0].Id]);
            await db.DisposeAsync();

            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            var bytes = await File.ReadAllTextAsync(paths.DatabasePath + (File.Exists(paths.DatabasePath + "-wal") ? "-wal" : ""));
            var main = await File.ReadAllTextAsync(paths.DatabasePath);
            Assert.DoesNotContain("secret.example.org", bytes + main);
            Assert.DoesNotContain("11111111-2222", bytes + main);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(home, true); } catch (IOException) { }
        }
    }
}
