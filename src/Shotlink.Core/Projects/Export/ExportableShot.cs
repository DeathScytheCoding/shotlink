namespace Shotlink.Core.Projects.Export;

/// <summary>
/// A format-neutral description of a single <see cref="Entities.Shot"/> as a bin. It carries the
/// shot identity, the display name used as the bin name, optional notes, the per-shot order, and
/// the ordered list of clips (ordered by <see cref="Entities.ShotClip.Order"/>) that belong to it.
///
/// Like <see cref="ExportableClip"/>, it contains no timeline or sequence concepts — it is the unit
/// every format exporter renders.
/// </summary>
public sealed class ExportableShot
{
    /// <summary>
    /// Gets the identity of the <see cref="Entities.Shot"/> that becomes the bin.
    /// </summary>
    public Guid ShotId { get; init; }

    /// <summary>
    /// Gets the shot name, used as the bin name.
    /// </summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets optional notes about the shot/bin, or <c>null</c>.</summary>
    public string? Notes { get; init; }

    /// <summary>
    /// Gets the per-shot order. Preserved so exporters can emit bins in a stable, meaningful order.
    /// </summary>
    public int Order { get; init; }

    /// <summary>
    /// Gets the clips linked to this shot, ordered by <see cref="Entities.ShotClip.Order"/>. A shot
    /// with no clips is still emitted with an empty collection so it stays reportable.
    /// </summary>
    public IReadOnlyList<ExportableClip> Clips { get; init; } = Array.Empty<ExportableClip>();
}
