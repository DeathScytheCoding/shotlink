using Microsoft.EntityFrameworkCore;
using Shotlink.Core.Entities;

namespace Shotlink.Core.Projects;

/// <summary>
/// Represents an open project in the application. A session wraps a single <see cref="ProductionContext"/>
/// store (a <c>.shotlink</c> file) together with the identity and dirty state needed by the UI.
/// </summary>
public interface IProjectSession
{
    /// <summary>
    /// Gets the project's unique identifier.
    /// </summary>
    Guid ProjectId { get; }

    /// <summary>
    /// Gets the physical path to the <c>.shotlink</c> file backing this session, or <c>null</c>
    /// when the project is unsaved (never written to disk).
    /// </summary>
    string? ProjectPath { get; }

    /// <summary>
    /// Gets the project's directory (the directory containing the <c>.shotlink</c> file), used as
    /// the base for resolving media relative hints, or <c>null</c> when the project is unsaved.
    /// </summary>
    string? ProjectRoot { get; }

    /// <summary>
    /// Gets the display name of the project (usually the file name without extension, or a
    /// generated name for unsaved projects).
    /// </summary>
    string Name { get; }

    /// <summary>
    /// Gets the <see cref="DbContextOptions{ProductionContext}"/> scoped to this project's store.
    /// Each operation must create a fresh short-lived context from these options.
    /// </summary>
    DbContextOptions<ProductionContext> Options { get; }

    /// <summary>
    /// Gets a value indicating whether the project has unsaved changes.
    /// </summary>
    bool IsDirty { get; }

    /// <summary>
    /// Gets a value indicating whether the project has never been saved to a physical path.
    /// Unsaved projects (new projects, or a project before its first Save) have this set to <c>true</c>.
    /// </summary>
    bool IsUnsaved { get; }

    /// <summary>
    /// Marks the project as having unsaved changes.
    /// </summary>
    void MarkDirty();

    /// <summary>
    /// Clears the unsaved-changes flag after a successful save.
    /// </summary>
    void ClearDirty();
}
