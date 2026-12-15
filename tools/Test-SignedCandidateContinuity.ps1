[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $ReviewedChecksums,
    [Parameter(Mandatory)][string] $SignedChecksums
)

$ErrorActionPreference = 'Stop'
$reviewed = @(Import-Csv -LiteralPath $ReviewedChecksums | Sort-Object Path)
$signed = @(Import-Csv -LiteralPath $SignedChecksums | Sort-Object Path)
if (!$reviewed.Count -or $reviewed.Count -ne $signed.Count) { throw 'Candidate file count changed during signing.' }
$executableFound = $false
for ($i = 0; $i -lt $reviewed.Count; $i++) {
    $before = $reviewed[$i]
    $after = $signed[$i]
    if ($before.Path -cne $after.Path) { throw 'Candidate paths changed during signing.' }
    if ($before.Path -ceq 'Shotlink.Desktop.exe') {
        if ($executableFound -or $before.SHA256 -eq $after.SHA256) { throw 'Executable signature did not change the file.' }
        $executableFound = $true
    } elseif ($before.Bytes -ne $after.Bytes -or $before.SHA256 -cne $after.SHA256) {
        throw "A file other than the executable changed during signing: $($before.Path)"
    }
}
if (!$executableFound) { throw 'Reviewed executable is missing.' }
Write-Output 'Only the reviewed executable changed during signing.'
