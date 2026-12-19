using System.ComponentModel;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using System.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Shotlink.Core.Entities;
using Shotlink.Core.Logging;
using Shotlink.Core.Projects;
using Shotlink.Core.Projects.Export;
using Shotlink.Core.Services;

namespace Shotlink.Core.ViewModels;

/// <summary>
/// Read-only right-pane view model for the Transfer page. Lists the clips linked to the currently
/// selected shot with richer per-clip metadata (duration, resolution, codec, file size) resolved
/// from the <see cref="FileEntry"/> rows. Mirrors <see cref="ShotListViewModel"/>'s no-throw
/// pattern: a database hiccup logs and clears the pane rather than surfacing an exception to the UI.
/// </summary>
public partial class TransferPaneViewModel : BaseViewModel
{
    private DbContextOptions<ProductionContext> _dbOptions = null!;
    private readonly ILogger<TransferPaneViewModel> _logger;
    private readonly PathResolver _pathResolver;
    private readonly IServiceProvider? _serviceProvider;
    private int _loadGeneration;
    private int _exportGeneration;

    /// <summary>
    /// Initializes a new instance of the <see cref="TransferPaneViewModel"/> class.
    /// </summary>
    /// <param name="dbOptions">The active store's context options. Re-pointed on project change.</param>
    /// <param name="logger">Diagnostic logger for load failures.</param>
    /// <param name="pathResolver">
    /// Stateless resolver that maps a <see cref="FileEntry"/> path to an absolute location. Shared
    /// via DI; do not construct a second path-resolution implementation.
    /// </param>
    public TransferPaneViewModel(
        DbContextOptions<ProductionContext> dbOptions,
        ILogger<TransferPaneViewModel> logger,
        PathResolver pathResolver)
        : this(dbOptions, logger, pathResolver, null!)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="TransferPaneViewModel"/> class with access to
    /// the application's service provider, used to resolve the format-neutral exporters.
    /// </summary>
    /// <param name="dbOptions">The active store's context options. Re-pointed on project change.</param>
    /// <param name="logger">Diagnostic logger for load/export failures.</param>
    /// <param name="pathResolver">
    /// Stateless resolver that maps a <see cref="FileEntry"/> path to an absolute location. Shared
    /// via DI; do not construct a second path-resolution implementation.
    /// </param>
    /// <param name="serviceProvider">The application's DI container, used to resolve exporters.</param>
    public TransferPaneViewModel(
        DbContextOptions<ProductionContext> dbOptions,
        ILogger<TransferPaneViewModel> logger,
        PathResolver pathResolver,
        IServiceProvider serviceProvider)
    {
        _dbOptions = dbOptions;
        _logger = logger;
        _pathResolver = pathResolver;
        _serviceProvider = serviceProvider;
        if (serviceProvider is not null)
            AvailableFormats = serviceProvider.GetServices<IProjectFormatExporter>().ToList();
    }


    /// <summary>
    /// Gets or sets the current active store's context options. Re-pointed by
    /// <see cref="MainWindowViewModel"/> when the active project changes, mirroring
    /// <see cref="ShotListViewModel.DbOptions"/>.
    /// </summary>
    public DbContextOptions<ProductionContext> DbOptions
    {
        get => _dbOptions;
        set
        {
            if (ReferenceEquals(_dbOptions, value))
                return;
            _dbOptions = value;
            Interlocked.Increment(ref _loadGeneration);
            Interlocked.Increment(ref _exportGeneration);
            Clips.Clear();
            HasShot = HasClips = IsLoading = false;
            IsExportInProgress = false;
            ExportSummary = string.Empty;
        }
    }

    /// <summary>
    /// Gets or sets the active project's directory, used as the base for resolving relative media
    /// hints when loading the shots to export. Null/empty for an unsaved session;
    /// <see cref="Projects.PathResolver"/> then falls back to the stored absolute
    /// <see cref="Entities.FileEntry.FilePath"/>. Re-pointed by <see cref="MainWindowViewModel"/>
    /// alongside <see cref="DbOptions"/> when the active project changes.
    /// </summary>
    public string? ProjectRoot { get; set; }

    /// <summary>Project name captured alongside <see cref="DbOptions"/> for export metadata.</summary>
    public string ProjectName { get; set; } = string.Empty;

    /// <summary>Project id captured alongside <see cref="DbOptions"/> for export metadata.</summary>
    public Guid ProjectId { get; set; }

    /// <summary>
    /// Gets the project exporters available for export, one entry per registered
    /// <see cref="Projects.Export.IProjectFormatExporter"/> resolved from the DI container. The UI
    /// enumerates this to build the Export dropdown. Empty when no service provider was supplied.
    /// </summary>
    public IReadOnlyList<IProjectFormatExporter> AvailableFormats { get; private set; } = Array.Empty<IProjectFormatExporter>();

    /// <summary>Whether an export is currently in progress.</summary>
    [ObservableProperty]
    private bool _isExportInProgress;

    /// <summary>A concise, user-facing summary of the last export (success, cancellation, or failure).</summary>
    [ObservableProperty]
    private string _exportSummary = string.Empty;

    /// <summary>The clips currently loaded for the selected shot, ordered by their link order.</summary>
    public ObservableCollection<TransferClipViewModel> Clips { get; } = new();

    /// <summary>Whether a clip load is currently in progress.</summary>
    [ObservableProperty]
    private bool _isLoading;

    /// <summary>Whether a shot is currently selected (so a shot-specific hint may be shown).</summary>
    [ObservableProperty]
    private bool _hasShot;

    /// <summary>Whether clips were loaded for the selected shot.</summary>
    [ObservableProperty]
    private bool _hasClips;

    /// <summary>
    /// True when a shot is selected but has no linked clips — used to show the "No clips linked"
    /// hint. Derived so it updates automatically as <see cref="HasShot"/> and <see cref="HasClips"/>
    /// change.
    /// </summary>
    public bool ShowNoClipsHint => HasShot && !HasClips;

    /// <summary>
    /// Loads the clips linked to <paramref name="shot"/>, ordered by their link <c>Order</c>. Each
    /// clip records the absolute media path resolved from the project root so the Desktop layer can
    /// offer the original file as a drag payload and skip missing media. When <paramref name="shot"/>
    /// is <c>null</c> the pane is cleared into the "select a shot" empty state. Failures are logged
    /// and cleared rather than thrown.
    /// </summary>
    /// <param name="shot">The selected shot, or <c>null</c> to clear the pane.</param>
    /// <param name="projectRoot">
    /// The active project's directory used as the base for resolving relative media hints. Null/empty
    /// for an unsaved session; <see cref="Projects.PathResolver"/> then falls back to the stored
    /// absolute <see cref="Shotlink.Core.Entities.FileEntry.FilePath"/>.
    /// </param>
    public async Task LoadForSelectedShotAsync(ShotItemViewModel? shot, string? projectRoot)
    {
        var generation = Interlocked.Increment(ref _loadGeneration);
        var options = _dbOptions;
        var root = projectRoot;
        try
        {
            if (shot is null)
            {
                Clips.Clear();
                HasShot = HasClips = false;
                IsLoading = false;
                return;
            }

            HasShot = true;
            IsLoading = true;

            await using var context = new ProductionContext(options);
            var links = await context.ShotClips
                .Where(sc => sc.ShotId == shot.ShotId)
                .OrderBy(sc => sc.Order)
                .Include(sc => sc.FileEntry)
                .ToListAsync();

            if (generation != Volatile.Read(ref _loadGeneration))
                return;

            Clips.Clear();
            foreach (var link in links)
            {
                if (link.FileEntry is { } fe)
                {
                    Clips.Add(new TransferClipViewModel(fe, _pathResolver.Resolve(fe, root), _pathResolver, root));
                }
            }

            HasClips = Clips.Count > 0;
        }
        catch (Exception ex)
        {
            if (generation != Volatile.Read(ref _loadGeneration))
                return;
            _logger.LogError(ex, "Failed to load clips for shot {ShotId}.", shot?.ShotId);
            Clips.Clear();
            HasShot = HasClips = false;
        }
        finally
        {
            if (generation == Volatile.Read(ref _loadGeneration))
                IsLoading = false;
        }
    }

    /// <summary>
    /// Exports the shots to the selected project format. Loads the shots from the active store via
    /// <see cref="Projects.Export.ExportQuery"/> and delegates to the chosen
    /// <see cref="Projects.Export.IProjectFormatExporter"/>. Reports progress through
    /// <see cref="ExportProgress"/> and surfaces a completion summary via
    /// <see cref="ExportSummary"/>.
    /// </summary>
    /// <param name="exporter">
    /// The exporter selected in the Export dropdown. Throws <see cref="ArgumentNullException"/> when
    /// no exporter is selected.
    /// </param>
    /// <param name="destinationPath">
    /// The target file (for file formats) or root folder (for the folder tree). The UI supplies this
    /// from its file/folder picker.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task ExportAsync(IProjectFormatExporter exporter, string destinationPath,
        CancellationToken cancellationToken, ManifestPrivacyMode? manifestPrivacyMode = null)
    {
        ArgumentNullException.ThrowIfNull(exporter);

        var generation = Interlocked.Increment(ref _exportGeneration);
        IsExportInProgress = true;
        ExportSummary = string.Empty;
        var options = _dbOptions;
        var projectRoot = ProjectRoot;
        var projectIdentity = new ManifestProjectIdentity(ProjectName,
            ProjectId == Guid.Empty ? string.Empty : ProjectId.ToString());

        try
        {
            var shots = await Task.Run(() => ExportQuery.LoadShotsAsync(
                options, projectRoot, cancellationToken, _pathResolver), cancellationToken);

            var result = exporter is ShotlinkBinManifestExporter manifestExporter
                ? await manifestExporter.ExportWithPrivacyAsync(shots, destinationPath, cancellationToken,
                    manifestPrivacyMode ?? ManifestPrivacyMode.Sharing, projectRoot, _exportProgress, projectIdentity)
                : await exporter.ExportAsync(shots, destinationPath, cancellationToken, _exportProgress);

            if (generation == Volatile.Read(ref _exportGeneration))
                ExportSummary = BuildSummary(result);
        }
        catch (OperationCanceledException)
        {
            if (generation == Volatile.Read(ref _exportGeneration))
                ExportSummary = "Export cancelled.";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Export failed to {Destination}.", destinationPath);
            if (generation == Volatile.Read(ref _exportGeneration))
                ExportSummary = $"Export failed: {ex.Message}";
        }
        finally
        {
            if (generation == Volatile.Read(ref _exportGeneration))
                IsExportInProgress = false;
        }
    }

    /// <summary>
    /// Builds a concise user-facing summary from an <see cref="Projects.Export.ProjectExportResult"/>.
    /// </summary>
    private static string BuildSummary(ProjectExportResult result)
    {
        var prefix = result.IsFolder
            ? $"Exported {result.ExportedCount} shot(s) to folder"
            : $"Exported {result.ExportedCount} shot(s) to file";

        var parts = new List<string> { $"{prefix} '{Path.GetFileName(result.DestinationPath)}'" };

        if (result.MissingCount > 0)
            parts.Add($"{result.MissingCount} missing clip(s)");
        if (result.ErrorsCount > 0)
            parts.Add($"{result.ErrorsCount} error(s)");

        return string.Join("; ", parts);
    }

    /// <summary>
    /// The progress sink forwarded to exporters. Reports 0-100 percent of the export work.
    /// </summary>
    private readonly Progress<int> _exportProgress = new();
}
