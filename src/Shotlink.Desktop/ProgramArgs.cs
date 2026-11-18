namespace Shotlink.Desktop;

/// <summary>
/// Minimal helpers for reading optional command-line flags before the UI is created.
/// Kept intentionally tiny — only the flags the startup path actually needs live here.
/// </summary>
internal static class ProgramArgs
{
    /// <summary>The command-line flag that selects the minimum logging severity.</summary>
    public const string LogLevelFlag = "--log-level";

    /// <summary>
    /// Returns the value of the first occurrence of <paramref name="flag"/> in
    /// <paramref name="args"/>, or <c>null</c> when the flag is absent. The value is the token
    /// immediately following the flag, so <c>--log-level warning</c> yields <c>warning</c>.
    /// </summary>
    public static string? GetValue(string[] args, string flag)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == flag)
            {
                return args[i + 1];
            }
        }

        return null;
    }
}
