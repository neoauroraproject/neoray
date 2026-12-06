using Neoray.Engine.Services;

namespace Neoray.Engine;

/// <summary>
/// Optional DI helpers when the host uses Microsoft.Extensions.DependencyInjection.
/// Kept dependency-free: callers can register manually without the extensions package.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Factory that builds a fully wired <see cref="AppEngine"/>.
    /// Prefer constructing <see cref="AppEngine"/> directly from the UI.
    /// </summary>
    public static AppEngine CreateDefaultEngine(string? dataRootOverride = null) =>
        new(dataRootOverride);

    public static PathsService CreatePaths(string? dataRootOverride = null) =>
        new(dataRootOverride);
}
