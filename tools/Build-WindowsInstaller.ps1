[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Candidate,
    [Parameter(Mandatory)][string] $Checksums,
    [Parameter(Mandatory)][string] $OutputDirectory,
    [string] $Compiler = 'ISCC.exe'
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $Candidate).Path
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
$relativeOutput = [IO.Path]::GetRelativePath($root, $output)
if (-not [IO.Path]::IsPathRooted($relativeOutput) -and $relativeOutput -ne '..' -and
    -not $relativeOutput.StartsWith('..' + [IO.Path]::DirectorySeparatorChar)) {
    throw 'Store the installer outside the candidate directory.'
}

& (Join-Path $PSScriptRoot 'Write-CandidateChecksums.ps1') -Candidate $root -Checksums $Checksums -Verify
$version = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $root 'Shotlink.Desktop.dll')).ProductVersion.Split('+')[0]
if ($version -notmatch '^\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?$') {
    throw "Unexpected Shotlink product version: $version"
}

$iscc = (Get-Command -Name $Compiler -CommandType Application -ErrorAction Stop).Source
$installer = Join-Path $output "Shotlink-$version-win-x64-Setup.exe"
if (Test-Path -LiteralPath $installer) {
    throw "Installer already exists: $installer"
}

& $iscc "/DCandidateDir=$root" "/DOutputDirectory=$output" "/DAppVersion=$version" (Join-Path $PSScriptRoot 'Shotlink.Setup.iss')
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $installer -PathType Leaf)) {
    throw 'Installer compilation failed.'
}

Get-FileHash -LiteralPath $installer -Algorithm SHA256
