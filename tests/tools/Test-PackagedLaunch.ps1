param(
    [Parameter(Mandatory)][string] $Candidate,
    [Parameter(Mandatory)][string] $OutputDirectory,
    [int] $StartupSeconds = 60
)

# Starts the published Shotlink.Desktop.exe, waits for its window, saves a screenshot of the
# desktop, asks it to close and checks the per-user log for errors. Used by the Windows acceptance
# workflow; also runnable by hand against an unpacked candidate.

$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path -LiteralPath (Join-Path $Candidate 'Shotlink.Desktop.exe')).Path
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$logDir = Join-Path $env:LOCALAPPDATA 'Shotlink\logs'
$started = Get-Date
$summary = [System.Collections.Generic.List[string]]::new()

Add-Type -AssemblyName System.Drawing, System.Windows.Forms
function Save-Screen([string] $name) {
    $bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bitmap = [System.Drawing.Bitmap]::new($bounds.Width, $bounds.Height)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    try {
        $graphics.CopyFromScreen($bounds.Location, [System.Drawing.Point]::Empty, $bounds.Size)
        $bitmap.Save((Join-Path $OutputDirectory "$name.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    } finally {
        $graphics.Dispose()
        $bitmap.Dispose()
    }
}

$vlc = Get-ChildItem "$env:ProgramFiles\VideoLAN\VLC\libvlc.dll" -ErrorAction SilentlyContinue
$summary.Add("VLC installed: $([bool]$vlc)")

$process = Start-Process -FilePath $exe -PassThru
$deadline = (Get-Date).AddSeconds($StartupSeconds)
while ($process.MainWindowHandle -eq 0 -and -not $process.HasExited -and (Get-Date) -lt $deadline) {
    Start-Sleep -Milliseconds 500
    $process.Refresh()
}
if ($process.HasExited) { throw "Shotlink exited during startup with code $($process.ExitCode)." }
if ($process.MainWindowHandle -eq 0) { throw "No Shotlink window appeared within $StartupSeconds seconds." }
Start-Sleep -Seconds 5
$process.Refresh()
$summary.Add("Window title: '$($process.MainWindowTitle)'")
$summary.Add("Working set after startup: $([math]::Round($process.WorkingSet64 / 1MB)) MB")
Save-Screen 'startup'

# The startup launcher is an owned modal window, so the main window is disabled and
# Process.CloseMainWindow() refuses to send it a close request. Close the launcher first, the
# way a user would dismiss it, then close the main window and allow time for async shutdown.
if (-not ('ShotlinkLaunchWindows' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

public static class ShotlinkLaunchWindows
{
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    public static List<IntPtr> VisibleWindows(int processId)
    {
        var found = new List<IntPtr>();
        EnumWindows((hWnd, _) =>
        {
            uint owner;
            GetWindowThreadProcessId(hWnd, out owner);
            if (owner == (uint)processId && IsWindowVisible(hWnd)) found.Add(hWnd);
            return true;
        }, IntPtr.Zero);
        return found;
    }

    public static bool Close(IntPtr hWnd) => PostMessage(hWnd, 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero);
}
'@
}

$main = $process.MainWindowHandle
$dialogs = [ShotlinkLaunchWindows]::VisibleWindows($process.Id) | Where-Object { $_ -ne $main }
$summary.Add("Other visible windows at startup (launcher): $(@($dialogs).Count)")
foreach ($dialog in $dialogs) { $null = [ShotlinkLaunchWindows]::Close($dialog) }
Start-Sleep -Seconds 3
$process.Refresh()
$closedCleanly = $false
if ($process.HasExited) {
    # By design, closing the launcher without choosing a project shuts Shotlink down.
    $closedCleanly = $process.ExitCode -eq 0
    $summary.Add("Closing the launcher shut Shotlink down (expected), exit code $($process.ExitCode).")
} else {
    Save-Screen 'after-launcher'
}

for ($attempt = 1; $attempt -le 3 -and -not $process.HasExited; $attempt++) {
    $accepted = $process.CloseMainWindow()
    if (-not $accepted) { $summary.Add("Close request $attempt was refused (main window disabled or gone).") }
    if ($process.WaitForExit(10000)) { $closedCleanly = $process.ExitCode -eq 0 }
    $process.Refresh()
}
if (-not $process.HasExited) {
    Save-Screen 'close-timeout'
    $process.Kill()
    $process.WaitForExit()
    $summary.Add('Close: did not exit after three close requests; killed (see close-timeout.png).')
} else {
    $summary.Add("Close: Shotlink exited with code $($process.ExitCode).")
}

$logs = Get-ChildItem -Path $logDir -File -ErrorAction SilentlyContinue | Where-Object LastWriteTime -ge $started.AddSeconds(-5)
$errors = @()
foreach ($log in $logs) {
    Copy-Item -LiteralPath $log.FullName -Destination $OutputDirectory
    $errors += Select-String -LiteralPath $log.FullName -Pattern '\[(Error|Critical) *\]'
}
$summary.Add("Log files written: $(@($logs).Count)")
$summary.Add("Log lines that look like errors: $(@($errors).Count)")
$errors | ForEach-Object { $summary.Add("  $($_.Line)") }

$summary | Out-File (Join-Path $OutputDirectory 'summary.txt') -Encoding utf8
$summary | ForEach-Object { Write-Output $_ }
if ($env:GITHUB_STEP_SUMMARY) {
    @('## Published app launch', '') + ($summary | ForEach-Object { "- $_" }) | Out-File $env:GITHUB_STEP_SUMMARY -Append -Encoding utf8
}

if (-not $closedCleanly) { throw 'Shotlink did not exit cleanly after a close request.' }
if (@($logs).Count -eq 0) { throw 'Shotlink did not write a log file.' }
if (@($errors).Count -gt 0) { throw 'The Shotlink log contains errors.' }
