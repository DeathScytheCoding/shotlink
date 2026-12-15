param(
    [Parameter(Mandatory)][string] $OutputDirectory,
    [string] $Ffmpeg = 'ffmpeg'
)

$ErrorActionPreference = 'Stop'
$output = [IO.Path]::GetFullPath($OutputDirectory)
if ((Test-Path -LiteralPath $output) -and (Get-ChildItem -LiteralPath $output -Force | Select-Object -First 1)) {
    throw 'The fixture directory must be empty.'
}
[IO.Directory]::CreateDirectory($output) | Out-Null
foreach ($extension in @('mp4', 'mov', 'm4v', 'mkv', 'avi', 'webm')) {
    $codec = if ($extension -eq 'webm') { 'libvpx-vp9' } else { 'libx264' }
    $format = if ($extension -eq 'm4v') { @('-f', 'mp4') } else { @() }
    & $Ffmpeg -hide_banner -loglevel error -nostdin -n -f lavfi -i 'testsrc2=size=320x180:rate=24' -t 2 -c:v $codec -pix_fmt yuv420p @format (Join-Path $output "sample.$extension")
    if ($LASTEXITCODE -ne 0) { throw "Fixture creation failed for $extension." }
}
$newline = [Environment]::NewLine
[IO.File]::WriteAllText((Join-Path $output 'playlist.mp4'), "ffconcat version 1.0" + $newline + "file 'sample.mp4'" + $newline)
Write-Output "Created local synthetic playback fixtures in $output"
