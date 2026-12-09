namespace Shotlink.Core.Entities;

/// <summary>
/// Holds the Shotlink project-file metadata stored inside a <c>.shotlink</c> file.
///
/// The manifest is the project's in-store identity card: it records the format version so an
/// incompatible file can be rejected on open, the project name, timestamps, and the portability
/// hints used to locate media after a project is moved to a different directory or computer
/// (<see cref="SourcePathHint"/> and <see cref="RelativeRootHint"/>).
/// </summary>
public class ShotlinkProjectManifest
{
    /// <summary>
    /// The current project-file format version. Incremented when the on-disk layout changes in a
    /// way that requires a migration on open; a lower version on disk triggers the older-project
    /// upgrade prompt. History: 1 = baseline; 2 = <c>Shot.Order</c> (migration 005).
    /// </summary>
    public const int CurrentFormatVersion = 2;

    /// <summary>
    /// Gets or sets the project's unique identifier. Must match the owning <see cref="Shot"/>'s
    /// <see cref="Shot.Id"/> so the manifest is unambiguously tied to a single project.
    /// </summary>
    public Guid ProjectId { get; set; }

    /// <summary>
    /// Gets or sets the human-readable project name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the format version written when this row was created.
    /// </summary>
    public int FormatVersion { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the project was created.
    /// </summary>
    public DateTime CreatedUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the project was last updated.
    /// </summary>
    public DateTime UpdatedUtc { get; set; }

    /// <summary>
    /// Gets or sets the absolute path to the project file when it was created/saved. Populated on
    /// Save and Save As. Used as the absolute fallback when a clip's relative hint cannot be
    /// resolved and to compute the relative root.
    /// </summary>
    public string? SourcePathHint { get; set; }

    /// <summary>
    /// Gets or sets the project directory (the parent of the <c>.shotlink</c> file). Media files
    /// are stored as paths relative to this root. Null when the project has no location yet.
    /// </summary>
    public string? RelativeRootHint { get; set; }

    /// <summary>
    /// Gets or sets the folder that holds the project's media files, as last scanned or relinked.
    ///
    /// When set, relative hints and missing-path resolution are computed relative to this folder
    /// instead of the project directory, which supports projects whose media lives outside the
    /// project folder (e.g. an external library that can be re-pointed). When null, media is
    /// expected to live inside the project directory and all relative hints are relative to
    /// <see cref="RelativeRootHint"/>. Null when the project has no location yet.
    /// </summary>
    public string? MediaFolderHint { get; set; }
}
