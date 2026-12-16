using Neoray.Engine.Models;
using Neoray.Engine.Safeguard;
using Xunit;
using Xunit.Abstractions;

namespace Neoray.Engine.Tests;

/// <summary>Hits the real geolocation / STUN services. Opt-in: set NEORAY_LIVE=1.</summary>
public class SafeguardLiveTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Live_GeoProvidersAndStun()
    {
        if (Environment.GetEnvironmentVariable("NEORAY_LIVE") != "1")
            return;

        var verdict = await new GeoLocator().LocateAsync(new AppSettings(), throughCore: false);
        foreach (var s in verdict.Samples)
            output.WriteLine($"{s.Provider,-10} ok={s.Success} cc={s.CountryCode} tz={s.TimeZone} err={s.Error}");
        output.WriteLine($"verdict cc={verdict.CountryCode} tz={verdict.TimeZone} conf={verdict.Confidence:P0} n={verdict.Responded}");

        var stun = await LeakTester.StunMappedAddressAsync();
        output.WriteLine($"stun matches geo ip: {stun?.ToString() == verdict.Ip} (stun ok={stun is not null})");

        Assert.True(verdict.Responded >= 3, "fewer than 3 providers answered");
    }
}
