param(
    [Parameter(Mandatory)][string] $Declarations,
    [Parameter(Mandatory)][string] $Report,
    [string] $PackageCache = $(if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget/packages' })
)

$ErrorActionPreference = 'Stop'
if (Test-Path -LiteralPath $Report) { throw 'The signature report already exists.' }
$packages = @(Import-Csv -LiteralPath $Declarations)
if ($packages.Count -eq 0) { throw 'No packages were listed.' }
$archives = @(foreach ($package in $packages) {
    $id = $package.Package.ToLowerInvariant()
    $version = $package.Version.ToLowerInvariant()
    $archive = Join-Path $PackageCache "$id/$version/$id.$version.nupkg"
    if (-not (Test-Path -LiteralPath $archive -PathType Leaf)) {
        throw "Restored archive is missing for $id $version."
    }
    $archive
})
& dotnet nuget verify --all --force-english-output @archives *> $Report
$exitCode = $LASTEXITCODE
if ($exitCode -ne 0) { throw "NuGet signature verification failed. See $Report." }
Write-Output "Verified signatures for $($archives.Count) NuGet archives."
