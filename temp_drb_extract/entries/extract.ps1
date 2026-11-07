Add-Type -AssemblyName System.IO.Compression.FileSystem
$base = (Get-Location).Path
$z = [System.IO.Compression.ZipFile]::OpenRead((Resolve-Path template.drb).Path)
foreach ($e in $z.Entries) {
    $out = $base + '\' + ($e.FullName -replace '/','_')
    $ms = New-Object System.IO.MemoryStream
    $s = $e.Open()
    $s.CopyTo($ms)
    $s.Close()
    [System.IO.File]::WriteAllBytes($out, $ms.ToArray())
    $ms.Dispose()
}
$z.Dispose()
Write-Output "done"
