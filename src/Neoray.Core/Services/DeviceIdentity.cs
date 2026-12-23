using System.Security.Cryptography;
using System.Text;

namespace Neoray.Engine.Services;

/// <summary>
/// What a subscription panel is told about this device, as request headers: panels with a device limit
/// (Remnawave and others) count devices by <c>x-hwid</c> and turn away apps that don't send one.
/// The id is a one-way hash made for Neoray only, so it can't be traced back to the machine's own id.
/// </summary>
public sealed record DeviceIdentity(string Id, string Os, string OsVersion, string Model, string AppVersion)
{
    public string UserAgent => "Neoray/" + AppVersion;

    /// <summary>Same machine, same id; nothing of <paramref name="machineId"/> can be read back from it.</summary>
    public static string HashId(string machineId)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes("neoray-hwid:" + machineId.Trim().ToLowerInvariant()));
        return new Guid(hash.AsSpan(0, 16)).ToString("D");
    }

    public void Apply(HttpRequestMessage request, bool sendDevice)
    {
        request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        if (!sendDevice || string.IsNullOrWhiteSpace(Id))
            return;
        Add(request, "x-hwid", Id);
        Add(request, "x-device-os", Os);
        Add(request, "x-ver-os", OsVersion);
        Add(request, "x-device-model", Model);
    }

    private static void Add(HttpRequestMessage request, string name, string value)
    {
        // Header values are plain ASCII; a model name with anything else is trimmed down to it.
        var clean = new string(value.Where(c => c is >= ' ' and <= '~').ToArray()).Trim();
        if (clean.Length > 0)
            request.Headers.TryAddWithoutValidation(name, clean.Length > 100 ? clean[..100] : clean);
    }
}

/// <summary>The panel refused this device: too many devices, or it wants an id that wasn't sent.</summary>
public sealed class SubscriptionDeviceException(string message) : Exception(message);
