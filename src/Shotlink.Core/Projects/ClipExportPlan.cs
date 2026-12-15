namespace Shotlink.Core.Projects;

/// <summary>Metadata-only estimate shown before a Copy to Folders operation is confirmed.</summary>
public sealed record ClipExportPlan(int LinkedClipCount, long EstimatedBytes);
