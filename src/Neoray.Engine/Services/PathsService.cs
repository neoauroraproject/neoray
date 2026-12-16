using Neoray.Engine.Models;

namespace Neoray.Engine.Services;

/// <summary>
/// Resolves Neoray application data directories under LocalApplicationData.
/// </summary>
public sealed class PathsService
{
    public PathsService(string? rootOverride = null)
    {
        Root = string.IsNullOrWhiteSpace(rootOverride)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Neoray")
            : rootOverride;

        Bin = Path.Combine(Root, "bin");
        Geo = Path.Combine(Root, "geo");
        Data = Path.Combine(Root, "data");
        Logs = Path.Combine(Root, "logs");
        Staging = Path.Combine(Root, "staging");
        Configs = Path.Combine(Data, "configs");
        DatabasePath = Path.Combine(Data, "neoray.db");
    }

    public string Root { get; }

    public string Bin { get; }

    public string Geo { get; }

    public string Data { get; }

    public string Logs { get; }

    public string Staging { get; }

    public string Configs { get; }

    public string DatabasePath { get; }

    public string SingBoxExe => Path.Combine(Bin, "sing-box.exe");

    public string XrayExe => Path.Combine(Bin, "xray.exe");

    public string GeoIpDat => Path.Combine(Geo, "geoip.dat");

    public string GeoSiteDat => Path.Combine(Geo, "geosite.dat");

    public string UpdaterExe => Path.Combine(Root, "Neoray.Updater.exe");

    public void EnsureDirectories()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(Bin);
        Directory.CreateDirectory(Geo);
        Directory.CreateDirectory(Data);
        Directory.CreateDirectory(Logs);
        Directory.CreateDirectory(Staging);
        Directory.CreateDirectory(Configs);
    }

    public string CoreConfigPath(CoreKind kind) =>
        Path.Combine(Configs, kind == CoreKind.SingBox ? "sing-box-config.json" : "xray-config.json");
}
