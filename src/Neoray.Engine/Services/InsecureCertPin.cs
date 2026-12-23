using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using Neoray.Protocols.Models;
using Neoray.Protocols.Parsing;
using ProtocolType = Neoray.Protocols.Models.ProtocolType;

namespace Neoray.Engine.Services;

/// <summary>
/// "Allow insecure" for servers only Xray can reach. Xray removed that option and refuses to start on
/// it; what it still accepts is the fingerprint of the certificate to trust. So Neoray asks the server
/// for its certificate right before connecting and hands Xray that fingerprint: the same trust as
/// "don't check", in the form Xray understands.
/// </summary>
public static class InsecureCertPin
{
    private const string PinKey = "pcs";

    public static bool IsNeeded(ProxyProfile p) =>
        ExtraJson.IsInsecure(p)
        && string.IsNullOrEmpty(p.PublicKey)
        && (string.Equals(p.Security, "tls", StringComparison.OrdinalIgnoreCase) || p.Type == ProtocolType.Trojan)
        && ExtraJson.Get(p, PinKey) is null;

    /// <summary>Adds the server's certificate to <paramref name="p"/>. False when it couldn't be read; the config is then left checking it.</summary>
    public static async Task<bool> ApplyAsync(ProxyProfile p, CancellationToken cancellationToken = default)
    {
        if (!IsNeeded(p))
            return false;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(6));
        try
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(p.Address, p.Port, limit.Token).ConfigureAwait(false);
            string? pin = null;
            await using var tls = new SslStream(tcp.GetStream());
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = p.Sni ?? p.Host ?? p.Address,
                RemoteCertificateValidationCallback = (_, cert, _, _) =>
                {
                    if (cert is not null)
                        pin = Convert.ToHexString(SHA256.HashData(cert.GetRawCertData())).ToLowerInvariant();
                    return true;
                },
            }, limit.Token).ConfigureAwait(false);
            if (pin is null)
                return false;
            ExtraJson.Set(p, PinKey, pin);
            return true;
        }
        catch (Exception e) when (e is SocketException or IOException or System.Security.Authentication.AuthenticationException
                                      or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }
}
