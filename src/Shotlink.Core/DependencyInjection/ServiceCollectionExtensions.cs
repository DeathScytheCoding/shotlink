using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shotlink.Core.Database;
using Shotlink.Core.Projects;
using Shotlink.Core.Projects.Export;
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

        // Recent-project history is app-wide state; a singleton persists it across sessions.
        services.AddSingleton<IRecentProjectStore, RecentProjectStore>();

        // The project service owns the active session and lifecycle coordination; keep it a singleton
        // so all view models observe the same active-project identity.
        services.AddSingleton<IProjectService, ProjectService>();

        // Path resolution is stateless and shared; the exporter is used for Save As / temp copies.
        services.AddSingleton<PathResolver>();
        services.AddSingleton<ProjectExporter>();

        // Clip copying for "Copy to Folders" is stateless; a singleton keeps a single shared instance.
        services.AddSingleton<ClipFolderExporter>();

        // Format-neutral project exporters. Each is a stateless singleton resolved by the UI from
        // IEnumerable<IProjectFormatExporter> so the dropdown can enumerate every available format.
        // The Shotlink JSON bin manifest is the recommended primary format; the folder tree is the
        // zero-risk fallback. The Resolve (.drb) exporter is a gated stub that fails fast.
        services.AddSingleton<IProjectFormatExporter, ShotlinkBinManifestExporter>();
        services.AddSingleton<IProjectFormatExporter, FolderTreeExporter>();
        services.AddSingleton<IProjectFormatExporter, ResolveBinExporter>();

        // The file scanner is stateless and thread-safe; a singleton keeps a single shared instance.
        services.AddSingleton<IFileScannerService, FileScannerService>();

        return services;
    }
}
