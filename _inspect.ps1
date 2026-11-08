$ErrorActionPreference = 'Stop'
$base = 'E:\Software Projects\shotlink'
Write-Host "=== Directory tree (src, tests, plans) ===" -ForegroundColor Cyan
foreach ($d in @('src','tests','plans','misc','temp')) {
  $p = Join-Path $base $d
  if (Test-Path $p) {
    Write-Host "`n-- $d --" -ForegroundColor Green
    Get-ChildItem -Recurse -Directory -Force $p | Where-Object { $_.Name -notin @('obj','bin') } | ForEach-Object { $_.FullName.Replace($base,'\') }
  }
}
Write-Host "`n=== Source files count ===" -ForegroundColor Cyan
$srcFiles = Get-ChildItem -Recurse -Filter *.cs -Force -Path $base | Where-Object { $_.FullName -notmatch '\\(obj|bin)\\' }
Write-Host "Total .cs files (excl obj/bin): $($srcFiles.Count)"
$srcFiles | ForEach-Object { $_.FullName.Replace($base,'\') } | Sort-Object | Format-Table -HideTableHeaders