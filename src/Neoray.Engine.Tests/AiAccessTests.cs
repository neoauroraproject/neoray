using Neoray.Engine.Services;
using Xunit;

namespace Neoray.Engine.Tests;

public class AiAccessTests
{
    [Fact]
    public void Rule_WithAllFieldsEmpty_NeverMatches() =>
        Assert.False(AiAccessService.Matches(new AiAccessService.Rule(), 403, "anything", ""));

    [Fact]
    public void BodyRule_IsCaseInsensitive() =>
        Assert.True(AiAccessService.Matches(new AiAccessService.Rule(Body: "Unsupported_Country"), 403,
            "{\"error\":{\"code\":\"unsupported_country\"}}", ""));

    [Fact]
    public void StatusAndBody_MustBothMatch()
    {
        var rule = new AiAccessService.Rule(403, "request not allowed");
        Assert.True(AiAccessService.Matches(rule, 403, "request not allowed", ""));
        Assert.False(AiAccessService.Matches(rule, 200, "request not allowed", ""));
    }

    [Fact]
    public void LocationRule_MatchesRedirectTarget() =>
        Assert.True(AiAccessService.Matches(new AiAccessService.Rule(Location: "app-unavailable-in-region"), 302,
            "", "https://www.anthropic.com/app-unavailable-in-region "));

    [Fact]
    public void EveryServiceHasProbes() =>
        Assert.All(AiAccessService.Services, s => Assert.NotEmpty(s.Probes));
}
