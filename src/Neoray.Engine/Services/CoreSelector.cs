using Neoray.Engine.Models;
using Neoray.Protocols.Models;

namespace Neoray.Engine.Services;

/// <summary>
/// Chooses sing-box vs Xray based on protocol capabilities and user preference.
/// </summary>
public sealed class CoreSelector
{
    /// <summary>
    /// Protocols that require sing-box (not available or incomplete on stock Xray).
    /// </summary>
    public static bool RequiresSingBox(ProtocolType type) =>
        type is ProtocolType.Hysteria
            or ProtocolType.Hysteria2
            or ProtocolType.TUIC
            or ProtocolType.Anytls
            or ProtocolType.Naive
            or ProtocolType.WireGuard;

    public CoreKind Select(ProxyProfile profile, AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(settings);

        if (RequiresSingBox(profile.Type))
            return CoreKind.SingBox;

        return settings.CorePreference;
    }

    public string ResolveExecutable(CoreKind kind, PathsService paths, AppSettings? settings = null)
    {
        // A user-supplied binary wins over the managed one in AppData.
        var custom = settings?.ExtraCorePath;
        if (!string.IsNullOrWhiteSpace(custom))
        {
            var path = custom.Trim();
            if (Directory.Exists(path))
            {
                var candidate = Path.Combine(path, kind == CoreKind.Xray ? "xray.exe" : "sing-box.exe");
                if (File.Exists(candidate))
                    return candidate;
            }
            else if (File.Exists(path))
            {
                var name = Path.GetFileNameWithoutExtension(path);
                var matchesKind = kind == CoreKind.Xray
                    ? name.Contains("xray", StringComparison.OrdinalIgnoreCase)
                    : name.Contains("sing-box", StringComparison.OrdinalIgnoreCase);
                if (matchesKind)
                    return path;
            }
        }

        return kind switch
        {
            CoreKind.Xray => paths.XrayExe,
            _ => paths.SingBoxExe,
        };
    }
}
