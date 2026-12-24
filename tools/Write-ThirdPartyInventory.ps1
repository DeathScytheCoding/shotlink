param(
    [Parameter(Mandatory)][string] $Candidate,
    [Parameter(Mandatory)][string] $OutputDirectory,
    [string] $AssetsFile = (Join-Path $PSScriptRoot '../src/Shotlink.Desktop/obj/project.assets.json'),
    [string] $PackageCache = $(if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget/packages' })
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $Candidate).Path
$output = [IO.Path]::GetFullPath($OutputDirectory)
$relativeOutput = [IO.Path]::GetRelativePath($root, $output)
if (-not [IO.Path]::IsPathRooted($relativeOutput) -and $relativeOutput -ne '..' -and
    -not $relativeOutput.StartsWith('..' + [IO.Path]::DirectorySeparatorChar)) {
    throw 'Write review evidence outside the candidate directory.'
}
if ((Test-Path -LiteralPath $output) -and (Get-ChildItem -LiteralPath $output -Force | Select-Object -First 1)) {
    throw 'The output directory must be empty.'
}
$deps = Get-Content -LiteralPath (Join-Path $root 'Shotlink.Desktop.deps.json') -Raw | ConvertFrom-Json -AsHashtable
$origins = @(& (Join-Path $PSScriptRoot 'Get-PublishedFileOrigins.ps1') -Candidate $root -AssetsFile $AssetsFile)
$libraries = @{}
$normalizedKeys = @{}
foreach ($library in $deps.libraries.GetEnumerator()) {
    $libraries[$library.Key] = $library.Value
    $normalizedKeys[($library.Key -replace '^runtimepack\.', '')] = $true
}
foreach ($origin in $origins | Where-Object Match -eq 'SHA256') {
    if (-not $normalizedKeys.ContainsKey($origin.Package)) {
        $libraries[$origin.Package] = @{ type = 'package' }
        $normalizedKeys[$origin.Package] = $true
    }
}
$rows = foreach ($library in $libraries.GetEnumerator() | Sort-Object Key) {
    if ($library.Value.type -notin @('package', 'runtimepack')) { continue }
    $parts = $library.Key.Split('/')
    $id = $parts[0] -replace '^runtimepack\.', ''
    $version = $parts[1]
    $packagePath = Join-Path $PackageCache (Join-Path $id.ToLowerInvariant() $version.ToLowerInvariant())
    $nuspec = Join-Path $packagePath ($id.ToLowerInvariant() + '.nuspec')
    $license = ''
    $licenseType = ''
    $copyright = ''
    $projectUrl = ''
    $repository = ''
    $archiveHash = ''
    $archiveHashMatchesCache = $false
    $noticeCount = 0
    if (Test-Path -LiteralPath $nuspec) {
        $archives = @(Get-ChildItem -LiteralPath $packagePath -Filter '*.nupkg' -File)
        if ($archives.Count -ne 1) { throw "Expected one restored package archive: $($library.Key)" }
        $archive = $archives[0].FullName
        $archiveHash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash
        $cacheHashPath = $archive + '.sha512'
        if (-not (Test-Path -LiteralPath $cacheHashPath)) { throw "Missing package cache hash: $($library.Key)" }
        $stream = [IO.File]::OpenRead($archive)
        try { $actualHash = [Convert]::ToBase64String([Security.Cryptography.SHA512]::HashData($stream)) }
        finally { $stream.Dispose() }
        $archiveHashMatchesCache = $actualHash -ceq (Get-Content -LiteralPath $cacheHashPath -Raw).Trim()
        if (-not $archiveHashMatchesCache) { throw "Package archive hash differs from the cache record: $($library.Key)" }
        [xml] $xml = Get-Content -LiteralPath $nuspec -Raw
        $metadata = $xml.SelectSingleNode("//*[local-name()='metadata']")
        $licenseNode = $metadata.SelectSingleNode("*[local-name()='license']")
        if ($null -ne $licenseNode) {
            $license = $licenseNode.InnerText
            $licenseType = $licenseNode.GetAttribute('type')
        }
        $copyright = $metadata.SelectSingleNode("*[local-name()='copyright']")?.InnerText
        $projectUrl = $metadata.SelectSingleNode("*[local-name()='projectUrl']")?.InnerText
        $repository = $metadata.SelectSingleNode("*[local-name()='repository']")?.GetAttribute('url')
        foreach ($notice in Get-ChildItem -LiteralPath $packagePath -File | Where-Object {
            $_.Name -match '^(license|licence|notice|copying|third[-_ ]party[-_ ]notices)(\.|$)'
        }) {
            $noticeCount++
            $noticeDir = Join-Path $output (Join-Path 'package-notices' (Join-Path $id $version))
            [IO.Directory]::CreateDirectory($noticeDir) | Out-Null
            Copy-Item -LiteralPath $notice.FullName -Destination (Join-Path $noticeDir $notice.Name)
        }
    }
    [pscustomobject]@{
        Package = $id; Version = $version; Type = $library.Value.type
        LicenseType = $licenseType; DeclaredLicense = $license
        Copyright = $copyright; ProjectUrl = $projectUrl; Repository = $repository
        ArchiveSHA256 = $archiveHash; ArchiveSHA512MatchesCache = $archiveHashMatchesCache
        RootNoticeCount = $noticeCount
        MetadataFound = (Test-Path -LiteralPath $nuspec)
    }
}
[IO.Directory]::CreateDirectory($output) | Out-Null
$origins | Export-Csv -LiteralPath (Join-Path $output 'published-file-origins.csv') -NoTypeInformation -Encoding utf8
$rows | Export-Csv -LiteralPath (Join-Path $output 'package-declarations.csv') -NoTypeInformation -Encoding utf8
if (@($rows | Where-Object { -not $_.MetadataFound }).Count -gt 0) {
    throw 'Package metadata is missing. Restore the candidate dependencies before generating the inventory.'
}
$files = Get-ChildItem -LiteralPath $root -Recurse -File | Sort-Object FullName | ForEach-Object {
    $relative = [IO.Path]::GetRelativePath($root, $_.FullName).Replace('\', '/')
    $category = if ($relative -match '^libvlc/.*/plugins/') { 'VLC plugin' }
        elseif ($relative -match '^libvlc/.*/lua/') { 'VLC script or resource' }
        elseif ($relative -match '^libvlc/') { 'VLC runtime or resource' }
        elseif ($_.Extension -in @('.ttf', '.otf', '.woff', '.woff2')) { 'Font' }
        elseif ($_.Extension -in @('.dll', '.exe')) { 'Binary' }
        else { 'Other file' }
    [pscustomobject]@{
        Path = $relative; Category = $category; Bytes = $_.Length
        SHA256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash
        LicenseReview = 'Pending'
    }
}
$files | Export-Csv -LiteralPath (Join-Path $output 'published-files.csv') -NoTypeInformation -Encoding utf8
$licenseDirectory = Join-Path $PSScriptRoot '../licenses/spdx'
$licenseOutput = Join-Path $output 'license-texts'
[IO.Directory]::CreateDirectory($licenseOutput) | Out-Null
foreach ($licenseFile in Get-ChildItem -LiteralPath $licenseDirectory -Filter '*.txt' -File) {
    Copy-Item -LiteralPath $licenseFile.FullName -Destination (Join-Path $licenseOutput $licenseFile.Name)
}
$notice = [Text.StringBuilder]::new()
[void]$notice.AppendLine('# Shotlink 1.0 third-party notices for review')
[void]$notice.AppendLine()
[void]$notice.AppendLine('This draft lists packages associated with the candidate. Review the per-file origins, native components, source obligations and package notices before distribution. It is not a release clearance.')
[void]$notice.AppendLine()
[void]$notice.AppendLine('Canonical SPDX license texts are in license-texts. Package-provided notices are in package-notices. License expressions and file declarations below come from package metadata.')
[void]$notice.AppendLine()
foreach ($row in $rows | Sort-Object Package, Version) {
    [void]$notice.AppendLine("## $($row.Package) $($row.Version)")
    [void]$notice.AppendLine()
    [void]$notice.AppendLine("- Package: https://www.nuget.org/packages/$($row.Package)/$($row.Version)")
    [void]$notice.AppendLine("- Declared license: $($row.DeclaredLicense) ($($row.LicenseType))")
    if ($row.Copyright) { [void]$notice.AppendLine("- Copyright: $($row.Copyright)") }
    if ($row.Repository) { [void]$notice.AppendLine("- Repository: $($row.Repository)") }
    if ($row.RootNoticeCount -gt 0) {
        [void]$notice.AppendLine("- Package notices: package-notices/$($row.Package)/$($row.Version)/")
    } else {
        [void]$notice.AppendLine('- No root notice file was found in the package cache.')
    }
    [void]$notice.AppendLine()
}
if ($rows | Where-Object Package -like 'VideoLAN.LibVLC*') {
    [void]$notice.AppendLine('## Native VLC components')
    [void]$notice.AppendLine()
    [void]$notice.AppendLine('The VideoLAN package declaration does not establish the terms for every plugin or codec. Review the matching files and applicable source and replacement obligations. Upstream source is available at https://download.videolan.org/videolan/vlc/3.0.24/ . Confirm that the corresponding build sources and instructions cover the redistributed binaries.')
}
$notice.ToString() | Set-Content -LiteralPath (Join-Path $output 'THIRD-PARTY-NOTICES.md') -Encoding utf8
@'
# Third-party review inventory

The CSV records package metadata from the Release dependency manifest and local NuGet cache. It also includes packages whose build assets match published files, including VLC. Archive SHA-256 values are recorded and SHA-512 is checked against the local cache record. The cache record is not independent proof of authenticity. Package declarations are not a determination of the licenses applicable to every published file.

The package-notices directory contains notice files found at the root of those cached packages. The published-files CSV inventories every candidate file and identifies VLC plugins, scripts and fonts by path. The origins CSV records identical SHA-256 matches in restored package files. Multiple matches may identify identical files from different package paths. Unmatched files require review and include application build outputs. Review missing declarations, embedded assets, transitive native components, font licenses and source or replacement obligations separately. The VideoLAN package declaration alone does not establish the terms for each VLC plugin or codec.

Keep this inventory with the candidate file checksums and SPDX manifest. Complete the license and source review before distributing any package.
'@ | Set-Content -LiteralPath (Join-Path $output 'README.md') -Encoding utf8
Write-Output "Recorded $($rows.Count) package declarations in $output"
