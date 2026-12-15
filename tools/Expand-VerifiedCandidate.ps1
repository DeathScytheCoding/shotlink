[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $ZipPath,
    [Parameter(Mandatory)][string] $Checksums,
    [Parameter(Mandatory)][string] $Destination
)

$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath($Destination)
if (Test-Path -LiteralPath $root) { throw 'Extraction destination must not exist.' }
$expected = @{}
$total = 0L
foreach ($file in (Import-Csv -LiteralPath $Checksums)) {
    $name = $file.Path
    if (!$name -or $name -match '(^/|\\|:|(^|/)\.\.?(/|$)|//|[\x00-\x1f])' -or
        $name.EndsWith('/') -or $file.SHA256 -notmatch '^[0-9a-fA-F]{64}$' -or
        $file.Bytes -notmatch '^\d+$' -or $expected.ContainsKey($name)) {
        throw 'Invalid or duplicate candidate checksum entry.'
    }
    foreach ($part in $name.Split('/')) {
        if ($part -match '[. ]$' -or $part -match '^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)' -or
            $part.IndexOfAny([IO.Path]::GetInvalidFileNameChars()) -ge 0) { throw 'Invalid candidate file name.' }
    }
    $length = [long]$file.Bytes
    if ($length -gt 1GB) { throw 'Candidate entry exceeds the size limit.' }
    $total += $length
    if ($total -gt 1GB -or $expected.Count -ge 10000) { throw 'Candidate exceeds extraction limits.' }
    $expected[$name] = $file
}
if (!$expected.ContainsKey('Shotlink.Desktop.exe')) { throw 'Candidate executable is missing.' }
$archive = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $ZipPath).Path)
try {
    if ($archive.Entries.Count -ne $expected.Count) { throw 'ZIP entry count differs from checksums.' }
    $seen = @{}
    foreach ($entry in $archive.Entries) {
        $name = $entry.FullName
        if (!$expected.ContainsKey($name) -or $seen.ContainsKey($name) -or
            $entry.Length -ne [long]$expected[$name].Bytes -or
            (($entry.ExternalAttributes -shr 16) -band 0xF000) -eq 0xA000) {
            throw 'Unexpected, duplicate, linked, or incorrectly sized ZIP entry.'
        }
        $seen[$name] = $true
    }
    [IO.Directory]::CreateDirectory($root) | Out-Null
    foreach ($entry in $archive.Entries) {
        $path = [IO.Path]::GetFullPath((Join-Path $root $entry.FullName))
        $relative = [IO.Path]::GetRelativePath($root, $path)
        if ([IO.Path]::IsPathRooted($relative) -or $relative -eq '..' -or $relative.StartsWith('..' + [IO.Path]::DirectorySeparatorChar)) {
            throw 'ZIP entry escapes the extraction directory.'
        }
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path)) | Out-Null
        $inputStream = $entry.Open()
        try {
            $outputStream = [IO.File]::Open($path, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
            try { $inputStream.CopyTo($outputStream) } finally { $outputStream.Dispose() }
        } finally { $inputStream.Dispose() }
    }
} finally { $archive.Dispose() }
& (Join-Path $PSScriptRoot 'Write-CandidateChecksums.ps1') -Candidate $root -Checksums $Checksums -Verify
