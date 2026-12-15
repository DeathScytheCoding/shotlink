[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Candidate,
    [Parameter(Mandatory)][string] $Checksums,
    [switch] $Verify
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $Candidate).Path
$output = [IO.Path]::GetFullPath($Checksums)
$relativeOutput = [IO.Path]::GetRelativePath($root, $output)
if (-not [IO.Path]::IsPathRooted($relativeOutput) -and $relativeOutput -ne '..' -and
    -not $relativeOutput.StartsWith('..' + [IO.Path]::DirectorySeparatorChar)) {
    throw 'Store checksums outside the candidate directory.'
}

$items = @(Get-ChildItem -LiteralPath $root -Recurse -Force)
if ($items | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }) {
    throw 'Candidate contains a reparse point.'
}
$files = @($items | Where-Object { -not $_.PSIsContainer })
if (-not (Test-Path -LiteralPath (Join-Path $root 'Shotlink.Desktop.exe') -PathType Leaf)) {
    throw 'Candidate executable is missing.'
}
if ($files | Where-Object { $_.Extension -in '.pdb', '.lib', '.drb' -or $_.Name -like 'ZstdSharp*' }) {
    throw 'Candidate contains development or deferred Resolve assets.'
}
$actual = @($files | ForEach-Object {
    [pscustomobject]@{
        Path = [IO.Path]::GetRelativePath($root, $_.FullName).Replace('\', '/')
        Bytes = $_.Length
        SHA256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash
    }
} | Sort-Object Path)

if ($Verify) {
    $expected = @(Import-Csv -LiteralPath $output | Sort-Object Path)
    if ($expected.Count -ne $actual.Count) { throw 'Candidate file count differs from checksums.' }
    for ($i = 0; $i -lt $actual.Count; $i++) {
        if ($expected[$i].Path -cne $actual[$i].Path -or
            [long]$expected[$i].Bytes -ne $actual[$i].Bytes -or
            $expected[$i].SHA256 -cne $actual[$i].SHA256) {
            throw "Candidate differs at $($actual[$i].Path)."
        }
    }
} else {
    if (Test-Path -LiteralPath $output) { throw 'Checksum file already exists.' }
    $actual | Export-Csv -LiteralPath $output -NoTypeInformation -NoClobber -Encoding utf8
}
Write-Output "Verified $($actual.Count) files, $((($actual | Measure-Object Bytes -Sum).Sum)) bytes."
