[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Candidate,
    [Parameter(Mandatory)][string] $Checksums,
    [Parameter(Mandatory)][string] $ZipPath
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $Candidate).Path
$zip = [IO.Path]::GetFullPath($ZipPath)
$relativeZip = [IO.Path]::GetRelativePath($root, $zip)
if (-not [IO.Path]::IsPathRooted($relativeZip) -and $relativeZip -ne '..' -and
    -not $relativeZip.StartsWith('..' + [IO.Path]::DirectorySeparatorChar)) {
    throw 'Store the ZIP outside the candidate directory.'
}
if (Test-Path -LiteralPath $zip) { throw 'ZIP already exists.' }
& (Join-Path $PSScriptRoot 'Write-CandidateChecksums.ps1') -Candidate $root -Checksums $Checksums -Verify

$created = $false
try {
    # CreateNew prevents a competing process from replacing an existing archive.
    $stream = [IO.File]::Open($zip, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
    $created = $true
    try {
        $archive = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create, $true)
        try {
            foreach ($file in (Import-Csv -LiteralPath $Checksums)) {
                $entry = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                    $archive, (Join-Path $root $file.Path), $file.Path, [IO.Compression.CompressionLevel]::Optimal)
            }
        } finally { $archive.Dispose() }
    } finally { $stream.Dispose() }

    $expected = @(Import-Csv -LiteralPath $Checksums)
    $archive = [IO.Compression.ZipFile]::OpenRead($zip)
    try {
        if ($archive.Entries.Count -ne $expected.Count) { throw 'ZIP entry count differs.' }
        $entries = @{}
        foreach ($entry in $archive.Entries) {
            if ($entries.ContainsKey($entry.FullName)) { throw 'Duplicate ZIP entry.' }
            $entries[$entry.FullName] = $entry
        }
        foreach ($file in $expected) {
            $entry = $entries[$file.Path]
            if ($null -eq $entry -or $entry.Length -ne [long]$file.Bytes) {
                throw "ZIP entry differs: $($file.Path)"
            }
            $entryStream = $entry.Open()
            try { $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($entryStream)) }
            finally { $entryStream.Dispose() }
            if ($hash -cne $file.SHA256) { throw "ZIP hash differs: $($file.Path)" }
        }
    } finally { $archive.Dispose() }
} catch {
    if ($created) { [IO.File]::Delete($zip) }
    throw
}
Get-FileHash -LiteralPath $zip -Algorithm SHA256
