$ErrorActionPreference = 'Stop'
$root = 'e:\Software Projects\shotlink'
Write-Host '=== Files containing ShotListViewModel ==='
Get-ChildItem -Path $root -Recurse -Filter '*.cs' -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -match 'ShotListViewModel' } |
    Select-Object FullName, LastWriteTime |
    ForEach-Object { 'L' + $_.FullName + ' (' + $_.LastWriteTime + ')' }

Write-Host '=== Any partial class ShotListViewModel parts ==='
$script:matches = @()
Get-ChildItem -Path $root -Recurse -Filter '*.cs' -ErrorAction SilentlyContinue |
    Where-Object { Select-String -Path $_.FullName -Pattern 'partial class ShotListViewModel' -Quiet } |
    ForEach-Object { $script:matches += $_.FullName }
$script:matches | ForEach-Object { Write-Host $_ }
Write-Host ('Total parts: ' + $script:matches.Count)
