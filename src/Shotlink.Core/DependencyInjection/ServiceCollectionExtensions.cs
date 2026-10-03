using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shotlink.Core.Database;
using Shotlink.Core.Services;

namespace Shotlink.Core.DependencyInjection;

/// <summary>
/// Registers the application's core services with a <see cref="IServiceCollection"/>.
/// This keeps service wiring UI-independent and reusable in tests.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the file-scanning data services (and their dependencies) as singletons.
    /// </summary>
    /// <param name="services">The service collection to register into.</param>
    /// <returns>The same <paramref name="services"/> instance for chaining.</returns>
    public static IServiceCollection AddShotlinkCore(this IServiceCollection services)
    {
        // DbContextOptions is a stable, immutable configuration object — safe as a singleton.
        services.AddSingleton(DatabaseService.CreateDbContextOptions());

        // The scanner is stateless and thread-safe; a singleton avoids re-creating it per resolution.
        services.AddSingleton<IFileScannerService, FileScannerService>();

        return services;
    }
}
