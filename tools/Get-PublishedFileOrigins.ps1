param(
    [Parameter(Mandatory)][string] $Candidate,
    [string] $AssetsFile = (Join-Path $PSScriptRoot '../src/Shotlink.Desktop/obj/project.assets.json')
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $Candidate).Path
$assets = Get-Content -LiteralPath $AssetsFile -Raw | ConvertFrom-Json -AsHashtable
$deps = Get-Content -LiteralPath (Join-Path $root 'Shotlink.Desktop.deps.json') -Raw | ConvertFrom-Json -AsHashtable
$packageFolders = @($assets.packageFolders.Keys)
if ($packageFolders.Count -eq 0) { throw 'No NuGet package folders were recorded in the assets file.' }

# Index published files first so that only possible matches need to be hashed
# in the package cache. Build assets such as VLC may be absent from .deps.json.
$published = @{}
foreach ($file in Get-ChildItem -LiteralPath $root -Recurse -File) {
    $key = $file.Name.ToLowerInvariant() + '|' + $file.Length
    $record = [pscustomobject]@{
        Path = [IO.Path]::GetRelativePath($root, $file.FullName).Replace('\', '/')
        Hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
        Matches = [Collections.Generic.List[object]]::new()
    }
    if (-not $published.ContainsKey($key)) { $published[$key] = [Collections.Generic.List[object]]::new() }
    $published[$key].Add($record)
}

function Find-PackageFileMatch {
    param([string] $PackageKey, [string] $PackageRoot, [string] $RelativePath)
    $source = Join-Path $PackageRoot $RelativePath
    if (-not [IO.File]::Exists($source)) { return }
    $info = [IO.FileInfo]::new($source)
    $key = $info.Name.ToLowerInvariant() + '|' + $info.Length
    if (-not $published.ContainsKey($key)) { return }
    $hash = (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash
    foreach ($record in $published[$key]) {
        if ($record.Hash -ceq $hash) {
            $record.Matches.Add([pscustomobject]@{
                Package = $PackageKey; SourcePath = $RelativePath.Replace('\', '/')
            })
        }
    }
}

foreach ($key in $assets.libraries.Keys | Sort-Object) {
    $library = $assets.libraries[$key]
    if ($library.type -ne 'package') { continue }
    $packageRoot = $null
    foreach ($folder in $packageFolders) {
        $possible = Join-Path $folder $library.path
        if ([IO.Directory]::Exists($possible)) { $packageRoot = $possible; break }
    }
    if ($null -eq $packageRoot) { throw "Restored package folder is missing: $key" }
    foreach ($relative in $library.files) {
        Find-PackageFileMatch $key $packageRoot $relative
    }
}

# Runtime packs are recorded in the publish manifest but may be absent from
# the assets file's library list.
foreach ($key in $deps.libraries.Keys | Sort-Object) {
    if ($deps.libraries[$key].type -ne 'runtimepack') { continue }
    $packageKey = $key -replace '^runtimepack\.', ''
    $parts = $packageKey.ToLowerInvariant().Split('/')
    $packageRoot = $null
    foreach ($folder in $packageFolders) {
        $possible = Join-Path $folder (Join-Path $parts[0] $parts[1])
        if ([IO.Directory]::Exists($possible)) { $packageRoot = $possible; break }
    }
    if ($null -eq $packageRoot) { throw "Restored runtime pack is missing: $key" }
    foreach ($file in Get-ChildItem -LiteralPath $packageRoot -Recurse -File) {
        $relative = [IO.Path]::GetRelativePath($packageRoot, $file.FullName)
        Find-PackageFileMatch $packageKey $packageRoot $relative
    }
}

foreach ($record in $published.Values | ForEach-Object { $_ } | Sort-Object Path) {
    if ($record.Matches.Count -eq 0) {
        [pscustomobject]@{ Path = $record.Path; SHA256 = $record.Hash; Package = ''; SourcePath = ''; Match = 'Unmatched' }
    } else {
        foreach ($match in $record.Matches | Sort-Object Package, SourcePath) {
            [pscustomobject]@{
                Path = $record.Path; SHA256 = $record.Hash; Package = $match.Package
                SourcePath = $match.SourcePath; Match = 'SHA256'
            }
        }
    }
}
