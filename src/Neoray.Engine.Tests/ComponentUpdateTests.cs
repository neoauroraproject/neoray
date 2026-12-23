using Neoray.Engine.Services;
using Xunit;

namespace Neoray.Engine.Tests;

public class ComponentUpdateTests
{
    [Theory]
    [InlineData("v1.14.11", "1.14.10", 1)]
    [InlineData("v1.14.10", "1.14.10", 0)]
    [InlineData("1.15.0-alpha.3", "1.15.0-alpha.12", -1)]
    [InlineData("1.15.0-rc.1", "1.15.0-beta.9", 1)]
    [InlineData("1.15.0", "1.15.0-rc.1", 1)]
    [InlineData("1.14.10", "1.15.0-alpha.1", -1)]
    [InlineData("202612192203", "202612182203", 1)]
    public void Versions_are_ordered(string a, string b, int expected) =>
        Assert.Equal(expected, ComponentUpdateService.CompareVersions(a, b));

    [Theory]
    [InlineData("sing-box version 1.14.10\n\nEnvironment: go1.25", "1.14.10")]
    [InlineData("sing-box version 1.15.0-beta.2\r\nTags: x", "1.15.0-beta.2")]
    [InlineData("Xray 26.11.9 (Xray, Penetrates Everything.) abc", "26.11.9")]
    [InlineData("something else", null)]
    public void Version_is_read_from_the_core(string output, string? expected) =>
        Assert.Equal(expected, ComponentUpdateService.ParseVersion(output));

    [Fact]
    public void Newest_release_with_a_windows_build_wins()
    {
        const string json = """
        [
          {"tag_name":"v1.14.12","draft":false,"prerelease":false,"body":"* fix","assets":[
             {"name":"sing-box-1.14.12-windows-amd64-legacy-windows-7.zip","browser_download_url":"https://x/legacy","size":5},
             {"name":"sing-box-1.14.12-windows-amd64.zip","browser_download_url":"https://x/a","size":5,"digest":"sha256:AB"}]},
          {"tag_name":"v1.15.0-beta.1","draft":false,"prerelease":true,"assets":[
             {"name":"sing-box-1.15.0-beta.1-windows-amd64.zip","browser_download_url":"https://x/b","size":7}]},
          {"tag_name":"v1.16.0-alpha.1","draft":false,"prerelease":true,"assets":[
             {"name":"sing-box-1.16.0-alpha.1-linux-amd64.tar.gz","browser_download_url":"https://x/c","size":7}]},
          {"tag_name":"v2.0.0","draft":true,"assets":[]}
        ]
        """;
        var r = ComponentUpdateService.Newest(json, EngineComponent.SingBox);
        Assert.Equal("v1.15.0-beta.1", r!.Tag);
        Assert.True(r.IsPrerelease);

        // "latest" answers with one object instead of a list.
        var first = System.Text.Json.Nodes.JsonNode.Parse(json)!.AsArray()[0]!.ToJsonString();
        var one = ComponentUpdateService.Newest(first, EngineComponent.SingBox);
        Assert.Equal("https://x/a", one!.Files[0].Url);
        Assert.Equal("ab", one.Files[0].Sha256);
    }
}
