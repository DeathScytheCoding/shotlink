using Microsoft.EntityFrameworkCore;
using Shotlink.Core.Entities;

namespace Shotlink.Core.Projects;

/// <summary>
/// Default <see cref="IProjectSession"/> implementation. Immutable identity (ProjectId, ProjectPath,
/// Name, Options) plus a mutable dirty flag. Not thread-safe; the owning <see cref="IProjectService"/>
/// guarantees single-threaded use of a session.
/// </summary>
public sealed class ProjectSession : IProjectSession
{
    private bool _isDirty;

    /// <summary>
    /// Initializes a new instance of the <see cref="ProjectSession"/> class.
    /// </summary>
    /// <param name="projectId">The project's unique identifier.</param>
    /// <param name="projectPath">The physical <c>.shotlink</c> path, or <c>null</c> for an unsaved project.</param>
    /// <param name="name">The display name.</param>
    /// <param name="options">The context options scoped to this project's store.</param>
    public ProjectSession(Guid projectId, string? projectPath, string name, DbContextOptions<ProductionContext> options)
    {
        ProjectId = projectId;
        ProjectPath = projectPath;
        Name = name;
        Options = options;
    }

    /// <inheritdoc />
    public Guid ProjectId { get; }

    /// <inheritdoc />
    public string? ProjectPath { get; }

    /// <inheritdoc />
    public string? ProjectRoot =>
        ProjectPath is null
            ? null
            : Path.GetDirectoryName(ProjectPath)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    /// <inheritdoc />
    public string Name { get; }

    /// <inheritdoc />
    public DbContextOptions<ProductionContext> Options { get; }

    /// <inheritdoc />
    public bool IsDirty
    {
        get => _isDirty;
        internal set
        {
            if (_isDirty != value)
            {
                _isDirty = value;
            }
        }
    }

    /// <inheritdoc />
    public bool IsUnsaved => ProjectPath is null;

    /// <inheritdoc />
    public void MarkDirty() => IsDirty = true;

    /// <inheritdoc />
    public void ClearDirty() => IsDirty = false;
}
