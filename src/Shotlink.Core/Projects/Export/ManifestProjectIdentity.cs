namespace Shotlink.Core.Projects.Export;

/// <summary>Identity captured with the project snapshot used to build a manifest.</summary>
public sealed record ManifestProjectIdentity(string Name, string Id);
