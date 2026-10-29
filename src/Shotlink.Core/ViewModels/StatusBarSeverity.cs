namespace Shotlink.Core.ViewModels;

/// <summary>
/// Describes how a status-bar message should be presented. Normal messages auto-clear after a
/// period of inactivity; warnings and errors are held for a longer window so the user has time to
/// read them.
/// </summary>
public enum StatusBarSeverity
{
    /// <summary>A routine informational message that auto-clears normally.</summary>
    Normal = 0,

    /// <summary>
    /// A warning that should be held on screen longer than a normal message (for example, a
    /// "files already in this project" notice) so the user has time to read it.
    /// </summary>
    Warning = 1,

    /// <summary>
    /// An error that should be held on screen even longer and styled prominently (for example, a
    /// "project name already exists" message).
    /// </summary>
    Error = 2,
}
