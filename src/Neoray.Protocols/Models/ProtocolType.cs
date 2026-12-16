namespace Neoray.Protocols.Models;

/// <summary>
/// Supported proxy / tunnel protocol kinds.
/// </summary>
public enum ProtocolType
{
    VMess,
    VLESS,
    Shadowsocks,
    Trojan,
    Hysteria,
    Hysteria2,
    TUIC,
    WireGuard,
    Socks,
    Http,
    Anytls,
    Naive,
    Custom,
}
