[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Directory,
    [switch] $Verify,
    [string] $Thumbprint
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $Directory).Path
$manifest = Join-Path $root 'release-sha256.csv'
$signature = "$manifest.p7s"
$items = @(Get-ChildItem -LiteralPath $root -Recurse -Force)
if ($items | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }) { throw 'Release contains a reparse point.' }
$actual = @($items | Where-Object { !$_.PSIsContainer -and $_.FullName -ne $manifest -and $_.FullName -ne $signature } |
    ForEach-Object {
        [pscustomobject]@{
            Path = [IO.Path]::GetRelativePath($root, $_.FullName).Replace('\', '/')
            Bytes = $_.Length
            SHA256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash
        }
    } | Sort-Object Path)
if (!$actual.Count) { throw 'Release contains no files.' }
if ($Verify) {
    if (!$Thumbprint) { throw 'An independently obtained publisher thumbprint is required.' }
    & (Join-Path $PSScriptRoot 'Protect-ReleaseManifest.ps1') -Manifest $manifest -Thumbprint $Thumbprint -Verify
    $expected = @(Import-Csv -LiteralPath $manifest | Sort-Object Path)
    if ($expected.Count -ne $actual.Count) { throw 'Release file count differs from the signed manifest.' }
    for ($i = 0; $i -lt $actual.Count; $i++) {
        if ($expected[$i].Path -cne $actual[$i].Path -or [long]$expected[$i].Bytes -ne $actual[$i].Bytes -or
            $expected[$i].SHA256 -cne $actual[$i].SHA256) { throw 'Release differs from the signed manifest.' }
    }
    Write-Output "Verified $($actual.Count) release files."
} else {
    if (Test-Path -LiteralPath $signature) { throw 'Release signature already exists.' }
    $actual | Export-Csv -LiteralPath $manifest -NoTypeInformation -NoClobber -Encoding utf8
    $protectTool = Join-Path $PSScriptRoot 'Protect-ReleaseManifest.ps1'
    Import-Module (Join-Path $PSScriptRoot 'ReleaseSigning.psm1') -Force
    Invoke-WithReleaseCertificate {
        param($certificate)
        & $protectTool -Manifest $manifest -Thumbprint $certificate.Thumbprint -Certificate $certificate
    }
}
