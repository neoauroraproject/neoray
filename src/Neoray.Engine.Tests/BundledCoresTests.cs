using Neoray.Engine.Services;
using Xunit;

namespace Neoray.Engine.Tests;

/// <summary>The installer's cores folder: copied on first start, updates kept, replaced by a newer bundle.</summary>
public sealed class BundledCoresTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "neoray-bundle-" + Guid.NewGuid().ToString("N"));
    private readonly string _bundle;
    private readonly PathsService _paths;
    private readonly AssetDownloader _assets;

    public BundledCoresTests()
    {
        _bundle = Path.Combine(_root, "install", "cores");
        _paths = new PathsService(Path.Combine(_root, "data"));
        _assets = new AssetDownloader(_paths);
    }

    private void MakeBundle(string id, string singBox)
    {
        Directory.CreateDirectory(Path.Combine(_bundle, "bin"));
        Directory.CreateDirectory(Path.Combine(_bundle, "geo"));
        File.WriteAllText(Path.Combine(_bundle, "bin", "sing-box.exe"), singBox);
        File.WriteAllText(Path.Combine(_bundle, "bin", "wintun.dll"), "wintun");
        File.WriteAllText(Path.Combine(_bundle, "geo", "geoip.dat"), "ip");
        File.WriteAllText(Path.Combine(_bundle, "geo", "geosite.dat"), "site");
        // With a BOM, as Windows PowerShell writes it.
        File.WriteAllText(Path.Combine(_bundle, "bundle.json"), "\uFEFF{ \"id\": \"" + id + "\" }");
    }

    [Fact]
    public void NoBundle_CopiesNothing() => Assert.Equal(0, _assets.InstallBundled(_bundle));

    [Fact]
    public void FirstStart_InstallsEverything()
    {
        MakeBundle("a", "core-1");
        Assert.Equal(4, _assets.InstallBundled(_bundle));
        Assert.True(_assets.HasRequiredCores(requireTun: true));
        Assert.True(_assets.HasGeoAssets());
        Assert.True(File.Exists(Path.Combine(_paths.Bin, "geosite.dat"))); // for Xray
    }

    [Fact]
    public void SameBundle_KeepsADownloadedUpdate_AndRefillsMissingFiles()
    {
        MakeBundle("a", "core-1");
        _assets.InstallBundled(_bundle);
        File.WriteAllText(_paths.SingBoxExe, "core-2 (downloaded update)");
        File.Delete(Path.Combine(_paths.Bin, "wintun.dll"));

        Assert.Equal(1, _assets.InstallBundled(_bundle));
        Assert.Equal("core-2 (downloaded update)", File.ReadAllText(_paths.SingBoxExe));
        Assert.True(_assets.HasWintun());
    }

    [Fact]
    public void NewInstallerBundle_ReplacesTheCores()
    {
        MakeBundle("a", "core-1");
        _assets.InstallBundled(_bundle);
        MakeBundle("b", "core-3");

        _assets.InstallBundled(_bundle);
        Assert.Equal("core-3", File.ReadAllText(_paths.SingBoxExe));
    }

    public void Dispose()
    {
        _assets.Dispose();
        try { Directory.Delete(_root, recursive: true); } catch { /* temp */ }
    }
}
