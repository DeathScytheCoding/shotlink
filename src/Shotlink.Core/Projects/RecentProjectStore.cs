using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace Shotlink.Core.Projects;

/// <summary>
/// Persists a small, capped list of recently used projects to a JSON file under the app data
/// directory. This is application state and never lives inside a <c>.shotlink</c> project file.
/// </summary>
public sealed class RecentProjectStore : IRecentProjectStore
{
    public const int MaxStoreBytes = 64 * 1024;
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
    };

    private readonly ILogger<RecentProjectStore> _logger;
    private readonly string _storePath;
    private readonly Func<string, string, Task> _writeTemporaryFileAsync;

    /// <summary>
    /// Initializes a new instance of the <see cref="RecentProjectStore"/> class.
    /// </summary>
    /// <param name="logger">The logger.</param>
    /// <param name="storePath">
    /// Optional override for the JSON store path. When null (the default), the store lives under
    /// the user's ApplicationData directory. Tests pass a temp path to isolate the store.
    /// </param>
    public RecentProjectStore(ILogger<RecentProjectStore> logger, string? storePath = null)
        : this(logger, storePath, static (path, contents) => File.WriteAllTextAsync(path, contents))
    {
    }

    internal RecentProjectStore(ILogger<RecentProjectStore> logger, string? storePath,
        Func<string, string, Task> writeTemporaryFileAsync)
    {
        _logger = logger;
        _storePath = storePath ?? GetStorePath();
        _writeTemporaryFileAsync = writeTemporaryFileAsync;
    }

    /// <summary>
    /// Gets the path to the JSON store. Stored in the user's ApplicationData directory so it is
    /// writable and deterministic across runs.
    /// </summary>
    public static string GetStorePath()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var shotlinkDir = Path.Combine(appData, "Shotlink");
        return Path.Combine(shotlinkDir, "recent-projects.json");
    }

    /// <summary>
    /// Gets the effective path to the JSON store.
    /// </summary>
    public string StorePath => _storePath;

    /// <inheritdoc />
    public async Task<IReadOnlyList<RecentProject>> GetAsync()
    {
        var path = _storePath;
        if (!File.Exists(path))
            return Array.Empty<RecentProject>();

        try
        {
            var info = new FileInfo(path);
            if (info.Length > MaxStoreBytes)
            {
                _logger.LogWarning("Recent-project history exceeds the supported size limit and was ignored.");
                return Array.Empty<RecentProject>();
            }

            var json = await File.ReadAllTextAsync(path);
            if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxStoreBytes)
            {
                _logger.LogWarning("Recent-project history exceeds the supported size limit and was ignored.");
                return Array.Empty<RecentProject>();
            }
            if (string.IsNullOrWhiteSpace(json))
                return Array.Empty<RecentProject>();

            var items = JsonSerializer.Deserialize<List<RecentProjectJson>>(json, SerializerOptions);
            if (items is null)
                return Array.Empty<RecentProject>();

            return items
                .OrderByDescending(i => i.LastOpenedUtc)
                .Select(i => i.ToRecentProject())
                .ToList();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to read recent-project history from {Path}.", path);
            return Array.Empty<RecentProject>();
        }
    }

    /// <inheritdoc />
    public async Task AddAsync(Guid projectId, string name, string path)
    {
        var items = await GetAsync();

        // Collapse any existing entry for the same path into one, marking it most-recent.
        var list = items.Where(i => i.Path != path).ToList();
        list.Insert(0, new RecentProject(projectId, name, path, DateTime.UtcNow));
        list = list.Take(MaxEntries).ToList();

        await SaveAsync(list);
    }

    /// <inheritdoc />
    public async Task RemoveAsync(Guid projectId)
    {
        var items = await GetAsync();
        var remaining = items.Where(i => i.ProjectId != projectId).ToList();
        if (remaining.Count == items.Count)
            return;

        await SaveAsync(remaining);
    }

    /// <inheritdoc />
    public async Task ClearAsync()
    {
        var path = _storePath;
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to clear recent-project history at {Path}.", path);
        }
    }

    private const int MaxEntries = 10;

    private async Task SaveAsync(List<RecentProject> items)
    {
        var path = _storePath;
        var tempPath = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            var json = JsonSerializer.Serialize(items, SerializerOptions);
            await _writeTemporaryFileAsync(tempPath, json);
            File.Move(tempPath, path, overwrite: true);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to write recent-project history to {Path}.", path);
        }
        finally
        {
            try
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not remove temporary recent-project history file.");
            }
        }
    }

    /// <summary>
    /// JSON-serializable projection of <see cref="RecentProject"/>. Kept separate so the persisted
    /// shape is stable and independent of the domain type.
    /// </summary>
    private sealed class RecentProjectJson
    {
        public Guid ProjectId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Path { get; set; } = string.Empty;
        public DateTime LastOpenedUtc { get; set; }

        public RecentProject ToRecentProject() =>
            new(ProjectId, Name, Path, LastOpenedUtc);
    }
}
