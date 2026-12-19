namespace Shotlink.Tests.Helpers;

/// <summary>
/// Creates fake <c>ffprobe</c> executables so tests are deterministic regardless of
/// whether a real ffprobe is installed. On Windows a <c>.bat</c> file is used;
/// elsewhere a shell script (best-effort executable bit).
/// </summary>
internal static class FakeFfprobe
{
    /// <summary>
    /// Creates a fake ffprobe that exits with a non-zero code (simulating a per-file failure).
    /// </summary>
    public static string CreateFailing(string dir, int exitCode = 1)
    {
        var name = $"ffprobe-fail-{Guid.NewGuid():N}";
        if (OperatingSystem.IsWindows())
        {
            var path = Path.Combine(dir, name + ".bat");
            File.WriteAllText(path, $"@echo off\r\nexit /b {exitCode}\r\n");
            return path;
        }

        var script = Path.Combine(dir, name + ".sh");
        File.WriteAllText(script, $"#!/bin/sh\nexit {exitCode}\n");
        MakeExecutable(script);
        return script;
    }

    /// <summary>
    /// Creates a fake ffprobe that prints the given JSON to stdout and exits 0.
    /// </summary>
    public static string CreateJson(string dir, string json)
    {
        var name = $"ffprobe-json-{Guid.NewGuid():N}";
        if (OperatingSystem.IsWindows())
        {
            var path = Path.Combine(dir, name + ".bat");
            File.WriteAllText(path, $"@echo off\r\necho {json}\r\n");
            return path;
        }

        var script = Path.Combine(dir, name + ".sh");
        File.WriteAllText(script, $"#!/bin/sh\necho '{json}'\n");
        MakeExecutable(script);
        return script;
    }

    /// <summary>Creates a fake ffprobe that waits long enough for a short test timeout to fire.</summary>
    public static string CreateSlow(string dir)
    {
        var name = $"ffprobe-slow-{Guid.NewGuid():N}";
        if (OperatingSystem.IsWindows())
        {
            var path = Path.Combine(dir, name + ".bat");
            File.WriteAllText(path, "@echo off\r\npowershell.exe -NoProfile -Command \"Start-Sleep -Seconds 30\"\r\n");
            return path;
        }

        var script = Path.Combine(dir, name + ".sh");
        File.WriteAllText(script, "#!/bin/sh\nsleep 30\n");
        MakeExecutable(script);
        return script;
    }

    private static void MakeExecutable(string path)
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo("chmod", $"+x \"{path}\"")
            {
                UseShellExecute = false
            };
            using var process = System.Diagnostics.Process.Start(psi);
            process?.WaitForExit();
        }
        catch
        {
            // Best-effort; only relevant on non-Windows.
        }
    }
}
