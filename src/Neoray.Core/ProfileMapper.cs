using System.Text.Json;
using Neoray.Engine.Models;
using Neoray.Protocols.Models;

namespace Neoray.Engine;

internal static class JsonDefaults
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    public static readonly JsonSerializerOptions Indented = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };
}

public static class ProfileMapper
{
    public static ProfileEntity FromProxyProfile(ProxyProfile profile, string groupId)
    {
        return new ProfileEntity
        {
            Id = string.IsNullOrWhiteSpace(profile.Id) ? Guid.NewGuid().ToString("N") : profile.Id,
            GroupId = groupId,
            Name = string.IsNullOrWhiteSpace(profile.Name) ? $"{profile.Type} {profile.Address}" : profile.Name,
            Protocol = profile.Type,
            Address = profile.Address,
            Port = profile.Port,
            ProfileJson = JsonSerializer.Serialize(profile, JsonDefaults.Options),
            RawShareLink = profile.RawShareLink,
            LatencyMs = profile.LatencyMs,
            UpdatedUtc = DateTimeOffset.UtcNow,
        };
    }

    public static ProxyProfile ToProxyProfile(ProfileEntity entity)
    {
        ProxyProfile? profile = null;
        try
        {
            profile = JsonSerializer.Deserialize<ProxyProfile>(entity.ProfileJson, JsonDefaults.Options);
        }
        catch (JsonException)
        {
            // fall through
        }

        if (profile is null)
        {
            profile = new ProxyProfile
            {
                Id = entity.Id,
                Name = entity.Name,
                Type = entity.Protocol,
                Address = entity.Address,
                Port = entity.Port,
                RawShareLink = entity.RawShareLink,
                LatencyMs = entity.LatencyMs,
                GroupId = entity.GroupId,
            };
        }
        else
        {
            profile.Id = entity.Id;
            profile.GroupId = entity.GroupId;
            if (string.IsNullOrWhiteSpace(profile.Name))
                profile.Name = entity.Name;
            profile.LatencyMs = entity.LatencyMs ?? profile.LatencyMs;
        }

        return profile;
    }
}
