namespace Neoray.Protocols.Models;

/// <summary>
/// Normalized proxy / outbound profile parsed from a share link or subscription.
/// </summary>
public sealed class ProxyProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = string.Empty;

    public ProtocolType Type { get; set; }

    public string Address { get; set; } = string.Empty;

    public int Port { get; set; }

    /// <summary>UUID (VMess/VLESS/TUIC) or equivalent identity.</summary>
    public string? Uuid { get; set; }

    public string? Password { get; set; }

    public string? Username { get; set; }

    /// <summary>Cipher / encryption method (e.g. VMess scy, SS method).</summary>
    public string? Encryption { get; set; }

    /// <summary>XTLS / vision flow, etc.</summary>
    public string? Flow { get; set; }

    /// <summary>Transport / network: tcp, ws, grpc, h2, quic, httpupgrade, …</summary>
    public string? Network { get; set; }

    /// <summary>Alias for <see cref="Network"/> used by some callers.</summary>
    public string? Transport
    {
        get => Network;
        set => Network = value;
    }

    /// <summary>tls, reality, or none.</summary>
    public string? Security { get; set; }

    public string? Sni { get; set; }

    /// <summary>TLS fingerprint (uTLS).</summary>
    public string? Fp { get; set; }

    public string? Alpn { get; set; }

    /// <summary>REALITY public key (pbk).</summary>
    public string? PublicKey { get; set; }

    /// <summary>REALITY short id (sid).</summary>
    public string? ShortId { get; set; }

    /// <summary>REALITY spider X (spx).</summary>
    public string? SpiderX { get; set; }

    public string? Path { get; set; }

    public string? Host { get; set; }

    /// <summary>gRPC service name (or path used as service name).</summary>
    public string? ServiceName { get; set; }

    /// <summary>Raw leftover query / protocol-specific JSON blob.</summary>
    public string? ExtraJson { get; set; }

    public string? RawShareLink { get; set; }

    public string? GroupId { get; set; }

    public int? LatencyMs { get; set; }

    public string? Country { get; set; }
}
