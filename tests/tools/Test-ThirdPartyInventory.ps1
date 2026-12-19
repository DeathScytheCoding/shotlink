$ErrorActionPreference = 'Stop'
$repository = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$tempParent = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$fixture = Join-Path $tempParent ('shotlink-inventory-test-' + [Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($fixture) | Out-Null
try {
    $cache = Join-Path $fixture 'packages'
    $candidate = Join-Path $fixture 'candidate'
    [IO.Directory]::CreateDirectory($candidate) | Out-Null
    $libraries = @{}
    foreach ($item in @(
        @{ Id = 'Example.Managed'; Name = 'managed.dll'; Content = 'managed' },
        @{ Id = 'Example.Native'; Name = 'native.dll'; Content = 'native' }
    )) {
        $relativeRoot = $item.Id.ToLowerInvariant() + '/1.0.0'
        $package = Join-Path $cache $relativeRoot
        [IO.Directory]::CreateDirectory($package) | Out-Null
        [IO.File]::WriteAllText((Join-Path $package $item.Name), $item.Content)
        [IO.File]::WriteAllText((Join-Path $candidate $item.Name), $item.Content)
        $id = $item.Id.ToLowerInvariant()
        [IO.File]::WriteAllText((Join-Path $package "$id.nuspec"),
            "<package><metadata><id>$($item.Id)</id><license type=`"expression`">MIT</license></metadata></package>")
        $archive = Join-Path $package "$id.1.0.0.nupkg"
        [IO.File]::WriteAllText($archive, $item.Content)
        $stream = [IO.File]::OpenRead($archive)
        try { $hash = [Convert]::ToBase64String([Security.Cryptography.SHA512]::HashData($stream)) }
        finally { $stream.Dispose() }
        [IO.File]::WriteAllText("$archive.sha512", $hash)
        $libraries["$($item.Id)/1.0.0"] = @{ type = 'package'; path = $relativeRoot; files = @($item.Name) }
    }
    [IO.File]::WriteAllText((Join-Path $candidate 'app.exe'), 'application')
    $deps = @{ libraries = @{ 'Example.Managed/1.0.0' = @{ type = 'package' } } }
    $deps | ConvertTo-Json -Depth 8 | Set-Content (Join-Path $candidate 'Shotlink.Desktop.deps.json')
    $assets = @{ libraries = $libraries; packageFolders = @{ $cache = @{} } }
    $assetsFile = Join-Path $fixture 'assets.json'
    $assets | ConvertTo-Json -Depth 8 | Set-Content $assetsFile
    $output = Join-Path $fixture 'inventory'
    $inventoryTool = Join-Path $repository 'tools/Write-ThirdPartyInventory.ps1'
    & $inventoryTool -Candidate $candidate -AssetsFile $assetsFile -PackageCache $cache -OutputDirectory $output
    $packages = @(Import-Csv (Join-Path $output 'package-declarations.csv'))
    $origins = @(Import-Csv (Join-Path $output 'published-file-origins.csv'))
    if ($packages.Count -ne 2 -or -not ($packages.Package -contains 'Example.Native')) {
        throw 'A package containing only published build assets was omitted.'
    }
    if (-not ($origins | Where-Object { $_.Path -eq 'native.dll' -and $_.Match -eq 'SHA256' })) {
        throw 'The native file was not matched by hash.'
    }
    if (-not ($origins | Where-Object { $_.Path -eq 'app.exe' -and $_.Match -eq 'Unmatched' })) {
        throw 'The application output should remain unmatched.'
    }
    if (-not (Test-Path -LiteralPath (Join-Path $output 'THIRD-PARTY-NOTICES.md')) -or
        -not (Test-Path -LiteralPath (Join-Path $output 'license-texts/LGPL-2.1-or-later.txt'))) {
        throw 'The review notice bundle is incomplete.'
    }
    $archive = Join-Path $cache 'example.native/1.0.0/example.native.1.0.0.nupkg'
    [IO.File]::WriteAllText("$archive.sha512", 'invalid')
    $rejected = $false
    try {
        & $inventoryTool -Candidate $candidate -AssetsFile $assetsFile -PackageCache $cache -OutputDirectory (Join-Path $fixture 'invalid')
    } catch {
        if ($_.Exception.Message -notmatch 'Package archive hash differs') { throw }
        $rejected = $true
    }
    if (-not $rejected) { throw 'A corrupt package cache hash was accepted.' }
    Write-Output 'Third-party inventory fixture passed.'
} finally {
    $resolved = [IO.Path]::GetFullPath($fixture)
    $parent = [IO.Path]::GetDirectoryName($resolved)
    if ($parent.TrimEnd([IO.Path]::DirectorySeparatorChar) -ne $tempParent.TrimEnd([IO.Path]::DirectorySeparatorChar) -or
        -not [IO.Path]::GetFileName($resolved).StartsWith('shotlink-inventory-test-')) {
        throw 'Refusing to clean up an unexpected fixture path.'
    }
    if (Test-Path -LiteralPath $resolved) { Remove-Item -LiteralPath $resolved -Recurse -Force }
}
