using Neoray.Engine.Locking;
using Xunit;

namespace Neoray.Engine.Tests;

public class LockedConfigTests
{
    private const string Link = "vless://11111111-2222-3333-4444-555555555555@example.org:443?security=tls&type=ws#Test";
    private const int FastRounds = 100_000; // the minimum; keeps the suite quick

    private static LockedPayload Payload(DateTimeOffset? expires = null) =>
        new() { ShareLink = Link, Name = "Frankfurt", ExpiresUtc = expires };

    [Fact]
    public void Round_trips_with_a_password()
    {
        var locked = LockedConfig.Seal(Payload(), "correct horse", FastRounds);

        var opened = LockedConfig.Open(locked, "correct horse", DateTimeOffset.UtcNow);

        Assert.True(opened.Ok);
        Assert.Equal(Link, opened.Payload!.ShareLink);
        Assert.Equal("Frankfurt", opened.Payload.Name);
    }

    [Fact]
    public void Round_trips_without_a_password()
    {
        var locked = LockedConfig.Seal(Payload(), null);

        Assert.True(LockedConfig.Open(locked, null, DateTimeOffset.UtcNow).Ok);
        Assert.False(LockedConfig.PeekHeader(locked)!.NeedsPassword);
    }

    [Fact]
    public void Hides_everything_about_the_server()
    {
        var locked = LockedConfig.Seal(Payload(), "pw", FastRounds);

        Assert.StartsWith(LockedConfig.Prefix, locked);
        Assert.DoesNotContain("example.org", locked);
        Assert.DoesNotContain("11111111", locked);
        Assert.DoesNotContain("Frankfurt", locked);
        Assert.DoesNotContain("vless", locked);
    }

    [Fact]
    public void Same_config_locks_differently_every_time()
    {
        Assert.NotEqual(LockedConfig.Seal(Payload(), "pw", FastRounds), LockedConfig.Seal(Payload(), "pw", FastRounds));
    }

    [Fact]
    public void Wrong_or_missing_password_does_not_open()
    {
        var locked = LockedConfig.Seal(Payload(), "right", FastRounds);

        Assert.Equal(LockError.WrongPasswordOrTampered, LockedConfig.Open(locked, "wrong", DateTimeOffset.UtcNow).Error);
        Assert.Equal(LockError.PasswordRequired, LockedConfig.Open(locked, null, DateTimeOffset.UtcNow).Error);
        Assert.True(LockedConfig.PeekHeader(locked)!.NeedsPassword);
    }

    [Fact]
    public void Expires_at_the_set_time()
    {
        var expires = DateTimeOffset.UtcNow.AddDays(3);
        var locked = LockedConfig.Seal(Payload(expires), "pw", FastRounds);

        Assert.True(LockedConfig.Open(locked, "pw", expires.AddMinutes(-1)).Ok);
        Assert.Equal(LockError.Expired, LockedConfig.Open(locked, "pw", expires.AddSeconds(1)).Error);
        Assert.Equal(expires.ToUnixTimeSeconds(), LockedConfig.PeekHeader(locked)!.ExpiresUtc!.Value.ToUnixTimeSeconds());
    }

    [Fact]
    public void Editing_the_expiry_breaks_the_lock()
    {
        var locked = LockedConfig.Seal(Payload(DateTimeOffset.UtcNow.AddDays(1)), "pw", FastRounds);
        var bytes = FromBase64Url(locked[LockedConfig.Prefix.Length..]);
        bytes[25 + 2] ^= 0x7F; // push the expiry years out

        var forged = LockedConfig.Prefix + ToBase64Url(bytes);

        Assert.Equal(LockError.WrongPasswordOrTampered, LockedConfig.Open(forged, "pw", DateTimeOffset.UtcNow).Error);
    }

    [Fact]
    public void Editing_the_ciphertext_breaks_the_lock()
    {
        var locked = LockedConfig.Seal(Payload(), null);
        var bytes = FromBase64Url(locked[LockedConfig.Prefix.Length..]);
        bytes[50] ^= 0x01;

        Assert.Equal(LockError.WrongPasswordOrTampered,
            LockedConfig.Open(LockedConfig.Prefix + ToBase64Url(bytes), null, DateTimeOffset.UtcNow).Error);
    }

    [Theory]
    [InlineData("vless://abc@host:1")]
    [InlineData("neoray://lock/1/")]
    [InlineData("neoray://lock/1/not*base64")]
    [InlineData("neoray://lock/1/AAAA")]
    public void Rejects_what_is_not_a_lock(string text)
    {
        var error = LockedConfig.Open(text, "pw", DateTimeOffset.UtcNow).Error;

        Assert.Contains(error, new[] { LockError.NotALock, LockError.BadFormat });
    }

    [Fact]
    public void Refuses_to_lock_twice()
    {
        var locked = LockedConfig.Seal(Payload(), null);

        Assert.Throws<ArgumentException>(() => LockedConfig.Seal(new LockedPayload { ShareLink = locked }, null));
    }

    [Fact]
    public void Local_secret_round_trips_and_detects_edits()
    {
        if (!OperatingSystem.IsWindows()) return;
        var protectedText = LocalSecret.ProtectString(Link, "test");

        Assert.DoesNotContain("example.org", protectedText);
        Assert.Equal(Link, LocalSecret.UnprotectString(protectedText, "test"));
        Assert.Null(LocalSecret.UnprotectString(protectedText, "other-purpose"));
    }

    [Fact]
    public void Clock_guard_refuses_a_clock_turned_back()
    {
        if (!OperatingSystem.IsWindows()) return;
        var path = Path.Combine(Path.GetTempPath(), "neoray-clock-" + Guid.NewGuid().ToString("N"));
        try
        {
            var guard = new ClockGuard(path);
            var now = DateTimeOffset.UtcNow;

            Assert.True(guard.Check(now));
            Assert.True(guard.Check(now - TimeSpan.FromMinutes(10))); // drift is fine
            Assert.False(guard.Check(now - TimeSpan.FromDays(2)));
            Assert.True(new ClockGuard(path).Check(now.AddHours(1))); // survives restarts
            Assert.False(new ClockGuard(path).Check(now));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static byte[] FromBase64Url(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }

    private static string ToBase64Url(byte[] b) =>
        Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
