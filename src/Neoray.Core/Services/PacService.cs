namespace Neoray.Engine.Services;

/// <summary>
/// Minimal PAC file generator (v2rayN-inspired). Host locally for browser PAC mode.
/// </summary>
public static class PacService
{
    public static string BuildPac(string proxyHost, int proxyPort, IEnumerable<string>? directHosts = null)
    {
        var directs = string.Join(", ", (directHosts ?? ["localhost", "127.0.0.1"]).Select(h => $"\"{h}\""));
        return $$"""
            function FindProxyForURL(url, host) {
              var direct = [{{directs}}];
              for (var i = 0; i < direct.length; i++) {
                if (dnsDomainIs(host, direct[i]) || host === direct[i]) return "DIRECT";
              }
              if (isPlainHostName(host) || shExpMatch(host, "10.*") || shExpMatch(host, "192.168.*") || shExpMatch(host, "127.*"))
                return "DIRECT";
              return "PROXY {{proxyHost}}:{{proxyPort}}; DIRECT";
            }
            """;
    }

    public static async Task WritePacFileAsync(string path, string proxyHost, int proxyPort, CancellationToken ct = default)
    {
        var pac = BuildPac(proxyHost, proxyPort);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, pac, ct).ConfigureAwait(false);
    }
}
