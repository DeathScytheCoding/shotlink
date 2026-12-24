param(
    [Parameter(Mandatory)][string] $Candidate,
    [Parameter(Mandatory)][string] $Inventory
)

# Fails when the notices shipped in a candidate no longer describe what it contains.
$ErrorActionPreference = 'Stop'
$licenses = Join-Path (Resolve-Path -LiteralPath $Candidate).Path 'licenses'
$noticePath = Join-Path $licenses 'THIRD-PARTY-NOTICES.md'
if (-not (Test-Path -LiteralPath $noticePath -PathType Leaf)) { throw 'The candidate has no third-party notices.' }
$problems = [Collections.Generic.List[string]]::new()
$notice = Get-Content -LiteralPath $noticePath -Raw

$listed = @{}
$packageSection = [regex]::Match($notice, '(?ms)^## Packages\s*$(.*?)(?=^## |\z)').Groups[1].Value
foreach ($row in [regex]::Matches($packageSection, '(?m)^\| (?<id>[^|]+?) \| (?<version>[^|]+?) \| (?<license>[^|]+?) \|')) {
    if ($row.Groups['id'].Value -in 'Package', '---') { continue }
    $listed["$($row.Groups['id'].Value)/$($row.Groups['version'].Value)"] = $row.Groups['license'].Value
}
$declared = @{}
foreach ($package in Import-Csv -LiteralPath (Join-Path $Inventory 'package-declarations.csv')) {
    $key = "$($package.Package)/$($package.Version)"
    $declared[$key] = $true
    if (-not $listed.ContainsKey($key)) { $problems.Add("Not listed in the notices: $key") }
    elseif ($package.LicenseType -eq 'expression' -and $listed[$key] -cne $package.DeclaredLicense) {
        $problems.Add("License differs for ${key}: $($listed[$key]) listed, $($package.DeclaredLicense) declared")
    }
}
foreach ($key in $listed.Keys) {
    if (-not $declared.ContainsKey($key)) { $problems.Add("Listed but not in the candidate: $key") }
}

foreach ($link in [regex]::Matches($notice, '\]\((?!https?://)(?<path>[^)]+)\)')) {
    $file = Join-Path $licenses $link.Groups['path'].Value
    if (-not (Test-Path -LiteralPath $file -PathType Leaf) -or (Get-Item -LiteralPath $file).Length -eq 0) {
        $problems.Add("Missing license text: $($link.Groups['path'].Value)")
    }
}

# Notices that packages supply must reach the candidate unchanged, apart from line endings.
function Get-NormalizedText([string] $Path) {
    [IO.File]::ReadAllText($Path).Replace("`r`n", "`n").Trim([char]0xFEFF, "`n")
}
$shipped = @{}
foreach ($file in Get-ChildItem -LiteralPath $licenses -Recurse -File) { $shipped[(Get-NormalizedText $file.FullName)] = $true }
$packageNotices = Join-Path $Inventory 'package-notices'
if (Test-Path -LiteralPath $packageNotices) {
    foreach ($file in Get-ChildItem -LiteralPath $packageNotices -Recurse -File) {
        if (-not $shipped.ContainsKey((Get-NormalizedText $file.FullName))) {
            $problems.Add("Package notice is not shipped: $([IO.Path]::GetRelativePath($packageNotices, $file.FullName))")
        }
    }
}

if ($problems.Count -gt 0) { throw "Third-party notices need an update:`n$(($problems | Sort-Object -Unique) -join "`n")" }
Write-Output "Notices cover all $($declared.Count) packages."
