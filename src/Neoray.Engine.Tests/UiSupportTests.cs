using System.Diagnostics;
using Neoray.Engine.Models;
using Neoray.Engine.Services;
using Neoray.Protocols.Models;
using Xunit;

namespace Neoray.Engine.Tests;

public class UiSupportTests
{
    [Theory]
    [InlineData("DE-F", "de")]
    [InlineData("us_01 premium", "us")]
    [InlineData("🇳🇱 Amsterdam", "nl")]
    [InlineData("Germany 2", "de")]
    [InlineData("Frankfurt-Hetzner", "de")]
    [InlineData("UK London", "gb")]
    [InlineData("Turkey vless ws", "tr")]
    [InlineData("vless ws tls", null)]
    [InlineData("node-17", null)]
    [InlineData("", null)]
    public void CountryHint_FromName(string name, string? expected) =>
        Assert.Equal(expected, CountryHint.FromName(name));

    [Fact]
    public void TrafficLine_Parses()
    {
        Assert.True(TrafficMonitor.TryParse("""{"up":1200,"down":56000}""", out var up, out var down));
        Assert.Equal((1200L, 56000L), (up, down));
        Assert.False(TrafficMonitor.TryParse("garbage", out _, out _));
    }

    [Fact]
    public async Task ClashApi_StreamsTrafficFromRealCore()
    {
        var exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Neoray", "bin", "sing-box.exe");
        if (!File.Exists(exe))
            return;

        var settings = new AppSettings { MixedPort = 20911, HttpPort = 20912, SocksPort = 20913, ClashApiPort = 20914 };
        var profile = new ProxyProfile
        {
            Name = "t", Type = ProtocolType.Shadowsocks, Address = "127.0.0.1", Port = 9,
            Encryption = "aes-128-gcm", Password = "x",
        };
        var cfg = Path.Combine(Path.GetTempPath(), $"neo-api-{Guid.NewGuid():N}.json");
        File.WriteAllText(cfg, new SingBoxConfigBuilder().Build(profile, settings));

        using var p = Process.Start(new ProcessStartInfo(exe, $"run -c \"{cfg}\"")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true,
        })!;
        try
        {
            using var monitor = new TrafficMonitor();
            var got = new TaskCompletionSource();
            monitor.Sample += (_, _, _, _) => got.TrySetResult();
            monitor.Start(settings.ClashApiPort);
            var done = await Task.WhenAny(got.Task, Task.Delay(8000));
            Assert.True(done == got.Task, "no /traffic sample from the core within 8s");
        }
        finally
        {
            try { p.Kill(entireProcessTree: true); } catch { /* ignore */ }
            File.Delete(cfg);
        }
    }
}
