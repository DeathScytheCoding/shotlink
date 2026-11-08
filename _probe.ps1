$ErrorActionPreference = 'Stop'
$base = $env:TEMP
Write-Host "TEMP = $base"
$sub = Join-Path $base ("probe_" + [guid]::NewGuid().ToString('N'))
try {
    $d = New-Item -ItemType Directory -Force -Path $sub
    Write-Host "created: $($d.FullName)"
    $file = Join-Path $d.FullName 'f.txt'
    'hi' | Out-File -FilePath $file -Encoding ascii
    Write-Host "wrote file OK: $(Test-Path $file)"
    Remove-Item -Recurse -Force $d -ErrorAction SilentlyContinue
    Write-Host "removed OK: $(Test-Path $sub)"
} catch {
    Write-Host "ERROR: $($_.Exception.GetType().FullName): $($_.Exception.Message)"
    Write-Host $_.Exception.StackTrace
}

# Also probe the exact path pattern used by CreateTempSubdirectory
try {
    $t = [System.IO.Directory]::CreateTempSubdirectory()
    Write-Host "CreateTempSubdirectory OK: $($t.FullName)"
    Remove-Item -Recurse -Force $t -ErrorAction SilentlyContinue
} catch {
    Write-Host "CreateTempSubdirectory ERROR: $($_.Exception.Message)"
}
