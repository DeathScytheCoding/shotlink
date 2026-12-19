namespace Shotlink.Core.Projects.Export;

/// <summary>Controls whether a JSON bin manifest includes private notes and absolute media paths.</summary>
public enum ManifestPrivacyMode
{
    /// <summary>Omit shot notes, use project relative media references, and redact external paths.</summary>
    Sharing,
    /// <summary>Include shot notes and absolute resolved media paths for trusted integrations.</summary>
    Full,
}
