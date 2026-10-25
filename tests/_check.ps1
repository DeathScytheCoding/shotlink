$ErrorActionPreference = 'Stop'
$path = 'src\Shotlink.Core\ViewModels\ShotListViewModel.cs'
$lines = Get-Content $path
Write-Host "File exists. Count: $($lines.Count). First line: [$($lines[0])]"
for ($i = 0; $i -lt $lines.Count; $i++) {
    if ($lines[$i] -match '_dbOptions') {
        Write-Host "L$($i+1): $($lines[$i])"
    }
}
Write-Host "=== Full ctor region (lines 80-95) ==="
for ($i = 79; $i -lt 95 -and $i -lt $lines.Count; $i++) {
    Write-Host "L$($i+1): $($lines[$i])"
}
