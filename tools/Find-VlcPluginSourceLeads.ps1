[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Candidate,
    [Parameter(Mandatory)][string] $SourceArchive,
    [Parameter(Mandatory)][string] $ExtractionDirectory,
    [Parameter(Mandatory)][string] $Report
)

$ErrorActionPreference = 'Stop'
$expected = 'E7CAB503D1D7D5849B89D2CF0E1EE60D0EF6D012407791B644B9CFC0CC225FDF'
if ((Get-FileHash -LiteralPath $SourceArchive -Algorithm SHA256).Hash -ne $expected) { throw 'Unexpected VLC source archive.' }
if ((Test-Path -LiteralPath $ExtractionDirectory) -or (Test-Path -LiteralPath $Report)) {
    throw 'Use new extraction and report paths.'
}
$extract = [IO.Path]::GetFullPath($ExtractionDirectory)
[IO.Directory]::CreateDirectory($extract) | Out-Null
& tar -xf (Resolve-Path -LiteralPath $SourceArchive).Path -C $extract
if ($LASTEXITCODE -ne 0) { throw 'VLC source extraction failed.' }
$sourceRoot = Join-Path $extract 'vlc-3.0.24/modules'
$pluginRoot = (Resolve-Path -LiteralPath (Join-Path $Candidate 'libvlc/win-x64/plugins')).Path
$plugins = @([IO.Directory]::EnumerateFiles($pluginRoot, 'lib*_plugin.dll', [IO.SearchOption]::AllDirectories))
if (!$plugins.Count) { throw 'No VLC plugins found.' }
$names = @{}
foreach ($plugin in $plugins) { $names[[IO.Path]::GetFileNameWithoutExtension($plugin)] = $true }
$leads = @{}
foreach ($recipe in [IO.Directory]::EnumerateFiles($sourceRoot, 'Makefile.am', [IO.SearchOption]::AllDirectories)) {
    $text = [IO.File]::ReadAllText($recipe) -replace '\\\r?\n[ \t]*', ' '
    foreach ($assignment in [regex]::Matches($text, '(?m)^[ \t]*(lib[\w-]+_plugin)_la_SOURCES[ \t]*\+?=[ \t]*(.*)$')) {
        $name = $assignment.Groups[1].Value
        if (!$names.ContainsKey($name)) { continue }
        $sourceList = $assignment.Groups[2].Value
        # Some modules reuse another plugin's source list in the same recipe.
        for ($i = 0; $i -lt 5; $i++) {
            $variable = [regex]::Match($sourceList, '\$\((lib[\w-]+_plugin_la_SOURCES)\)')
            if (!$variable.Success) { break }
            $definition = [regex]::Match($text, '(?m)^[ \t]*' + [regex]::Escape($variable.Groups[1].Value) + '[ \t]*=[ \t]*(.*)$')
            if (!$definition.Success) { break }
            $sourceList = $sourceList.Replace($variable.Value, $definition.Groups[1].Value)
        }
        foreach ($source in ($sourceList -split '\s+')) {
            if ($source -notmatch '^[\w./-]+\.(c|cpp|m|mm)$' -or $source.Contains('..')) { continue }
            $file = Join-Path $sourceRoot $source
            if (![IO.File]::Exists($file)) { $file = Join-Path ([IO.Path]::GetDirectoryName($recipe)) $source }
            if (![IO.File]::Exists($file)) { continue }
            $content = [IO.File]::ReadAllText($file)
            $header = $content.Substring(0, [Math]::Min(6000, $content.Length))
            $license = if ($header -match 'GNU Lesser General Public License') { 'LGPL mention' }
                elseif ($header -match 'GNU General Public License') { 'GPL mention' }
                elseif ($header -match 'MIT License|Permission is hereby granted') { 'MIT-style mention' }
                elseif ($header -match 'BSD|Redistribution and use') { 'BSD-style mention' }
                else { 'Unclassified header' }
            $lead = [pscustomobject]@{ Source = [IO.Path]::GetRelativePath($extract, $file).Replace('\', '/'); Header = $license }
            $leads[$name] = @($leads[$name] | Where-Object { $null -ne $_ }) + $lead
        }
    }
}
$rows = @(foreach ($plugin in $plugins) {
    $stem = [IO.Path]::GetFileNameWithoutExtension($plugin)
    $matches = @($leads[$stem] | Where-Object { $null -ne $_ })
    if (!$matches.Count) {
        [pscustomobject]@{ Plugin = [IO.Path]::GetRelativePath($pluginRoot, $plugin).Replace('\', '/'); SourceLead = ''; Header = 'No recipe match'; Review = 'Required' }
    } else {
        foreach ($match in $matches) {
            [pscustomobject]@{ Plugin = [IO.Path]::GetRelativePath($pluginRoot, $plugin).Replace('\', '/'); SourceLead = $match.Source; Header = $match.Header; Review = 'Required' }
        }
    }
})
$rows | Sort-Object Plugin, SourceLead | Export-Csv -LiteralPath $Report -NoTypeInformation -NoClobber -Encoding utf8
Write-Output "Recorded source leads for $($plugins.Count) plugins. Conditional build recipes and licenses require manual review."
