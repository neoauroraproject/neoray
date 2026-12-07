using Neoray.Engine.Services;
using Xunit;

namespace Neoray.Engine.Tests;

public class AppUpdateTests
{
    [Theory]
    [InlineData("v0.2.0", "0.1.0", true)]
    [InlineData("0.1.1", "0.1.0", true)]
    [InlineData("v0.1.0", "0.1.0", false)]
    [InlineData("v0.1.0-beta", "0.1.0", false)]
    [InlineData("v0.0.9", "0.1.0", false)]
    [InlineData("latest", "0.1.0", false)]
    public void IsNewer_ComparesReleaseTags(string tag, string current, bool expected) =>
        Assert.Equal(expected, AppUpdateService.IsNewer(tag, Version.Parse(current)));

    [Theory]
    [InlineData("Neoray-Setup-0.1.0.exe", true)]
    [InlineData("Neoray-Setup-0.1.0.exe.sha256", false)]
    [InlineData("Neoray-win-x64.zip", false)]
    public void IsInstaller_MatchesSetupExe(string name, bool expected) =>
        Assert.Equal(expected, AppUpdateService.IsInstaller(name));

    [Fact]
    public void ParseSha256_ReadsHashFileFormats()
    {
        var h = new string('a', 63) + "F";
        Assert.Equal(h.ToLowerInvariant(), AppUpdateService.ParseSha256($"{h}  Neoray-Setup-0.1.0.exe\r\n"));
        Assert.Equal(h.ToLowerInvariant(), AppUpdateService.ParseSha256($"{h} *Neoray-Setup-0.1.0.exe"));
        Assert.Null(AppUpdateService.ParseSha256("not a hash"));
    }
}
