[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Candidate,
    [Parameter(Mandatory)][string] $OfficialZip,
    [Parameter(Mandatory)][string] $Report
)

$ErrorActionPreference = 'Stop'
# SHA-256 published for the VideoLAN 3.0.24 win64 archive and verified during review.
$expectedArchiveHash = 'FCF30850371AD10C9373CC4F0F4501E7DEE49E3E9AE9F20C72FB2661A1CA6323'
if ((Get-FileHash -LiteralPath $OfficialZip -Algorithm SHA256).Hash -ne $expectedArchiveHash) {
    throw 'The official VLC archive does not match the pinned SHA-256.'
}
$root = (Resolve-Path -LiteralPath (Join-Path $Candidate 'libvlc/win-x64')).Path
$output = [IO.Path]::GetFullPath($Report)
$relative = [IO.Path]::GetRelativePath($root, $output)
if (![IO.Path]::IsPathRooted($relative) -and $relative -ne '..' -and
    !$relative.StartsWith('..' + [IO.Path]::DirectorySeparatorChar)) { throw 'Store the report outside the candidate.' }
if (Test-Path -LiteralPath $output) { throw 'The correspondence report already exists.' }
$zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $OfficialZip).Path)
try {
    $entries = @{}
    foreach ($entry in $zip.Entries) {
        if ($entries.ContainsKey($entry.FullName)) { throw 'Duplicate upstream ZIP entry.' }
        $entries[$entry.FullName] = $entry
    }
    $rows = @(foreach ($file in [IO.Directory]::EnumerateFiles($root, '*', [IO.SearchOption]::AllDirectories)) {
        $name = [IO.Path]::GetRelativePath($root, $file).Replace('\', '/')
        $entry = $entries["vlc-3.0.24/$name"]
        if (!$entry) { throw "VLC file absent from official archive: $name" }
        $stream = $entry.Open()
        try { $upstreamHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) }
        finally { $stream.Dispose() }
        $hash = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
        if ($hash -ne $upstreamHash) { throw "VLC file differs from official archive: $name" }
        [pscustomobject]@{ Path = $name; SHA256 = $hash; UpstreamArchiveSHA256 = $expectedArchiveHash }
    })
} finally { $zip.Dispose() }
if (!$rows.Count) { throw 'No VLC files were found.' }
$rows | Sort-Object Path | Export-Csv -LiteralPath $output -NoTypeInformation -NoClobber -Encoding utf8
Write-Output "Matched $($rows.Count) VLC files to the official VideoLAN archive."
