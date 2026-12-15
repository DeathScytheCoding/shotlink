using System;
using System.IO;

namespace Shotlink.Desktop;

internal static class InstalledVlc
{
    internal const string OverrideVariable = "SHOTLINK_VLC_DIR";

    internal static string GetDirectory()
    {
        var overrideDirectory = Environment.GetEnvironmentVariable(OverrideVariable);
        if (!string.IsNullOrWhiteSpace(overrideDirectory))
        {
            if (Path.IsPathFullyQualified(overrideDirectory) && ContainsRuntime(overrideDirectory))
                return Path.GetFullPath(overrideDirectory);

            throw new ConfigurationException(
                "Video preview is unavailable. Set SHOTLINK_VLC_DIR to the full path of your VLC 3.x x64 folder.");
        }

        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (!string.IsNullOrEmpty(programFiles))
        {
            var installed = Path.Combine(programFiles, "VideoLAN", "VLC");
            if (ContainsRuntime(installed))
                return installed;
        }

        throw new ConfigurationException(
            "Video preview is unavailable. Install VLC 3.x x64 from VideoLAN or set SHOTLINK_VLC_DIR to its folder.");
    }

    private static bool ContainsRuntime(string directory) =>
        File.Exists(Path.Combine(directory, "libvlc.dll")) &&
        File.Exists(Path.Combine(directory, "libvlccore.dll")) &&
        Directory.Exists(Path.Combine(directory, "plugins"));

    internal sealed class ConfigurationException(string message) : Exception(message);
}
