$ErrorActionPreference = 'Stop'
$repository = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$tool = Join-Path $repository 'tools/Test-ThirdPartyNotices.ps1'
$fixture = Join-Path ([IO.Path]::GetTempPath()) ('shotlink-notices-test-' + [Guid]::NewGuid().ToString('N'))
$licenses = Join-Path $fixture 'candidate/licenses'
$inventory = Join-Path $fixture 'inventory'
$packageNotice = Join-Path $inventory 'package-notices/Example/1.0.0'
[IO.Directory]::CreateDirectory($licenses) | Out-Null
[IO.Directory]::CreateDirectory($packageNotice) | Out-Null
$notice = "## Packages`n`n| Package | Version | License | Texts |`n| --- | --- | --- | --- |`n| Example | 1.0.0 | MIT | [MIT.txt](MIT.txt) |`n"
$declarations = "Package,Version,LicenseType,DeclaredLicense`nExample,1.0.0,expression,MIT`n"

function Reset-Fixture {
    [IO.File]::WriteAllText((Join-Path $licenses 'THIRD-PARTY-NOTICES.md'), $notice)
    [IO.File]::WriteAllText((Join-Path $licenses 'MIT.txt'), "terms`n")
    [IO.File]::WriteAllText((Join-Path $packageNotice 'LICENSE'), "terms`r`n")
    [IO.File]::WriteAllText((Join-Path $inventory 'package-declarations.csv'), $declarations)
}
function Assert-Rejected([string] $Expected, [scriptblock] $Change) {
    Reset-Fixture
    & $Change
    $message = ''
    try { & $tool -Candidate (Join-Path $fixture 'candidate') -Inventory $inventory | Out-Null }
    catch { $message = $_.Exception.Message }
    if (-not $message.Contains($Expected)) { throw "Expected '$Expected' but got '$message'." }
}

try {
    Reset-Fixture
    & $tool -Candidate (Join-Path $fixture 'candidate') -Inventory $inventory | Out-Null
    $csv = Join-Path $inventory 'package-declarations.csv'
    Assert-Rejected 'Not listed in the notices: Extra/2.0.0' { [IO.File]::AppendAllText($csv, "Extra,2.0.0,expression,MIT`n") }
    Assert-Rejected 'Listed but not in the candidate: Example/1.0.0' { [IO.File]::WriteAllText($csv, $declarations.Replace('1.0.0', '1.0.1')) }
    Assert-Rejected 'License differs for Example/1.0.0' { [IO.File]::WriteAllText($csv, $declarations.Replace(',MIT', ',Apache-2.0')) }
    Assert-Rejected 'Missing license text: MIT.txt' { [IO.File]::Delete((Join-Path $licenses 'MIT.txt')) }
    Assert-Rejected 'Package notice is not shipped' { [IO.File]::WriteAllText((Join-Path $packageNotice 'LICENSE'), 'new terms') }
    Assert-Rejected 'The candidate has no third-party notices.' { [IO.File]::Delete((Join-Path $licenses 'THIRD-PARTY-NOTICES.md')) }
} finally {
    [IO.Directory]::Delete($fixture, $true)
}
Write-Output 'Notice coverage checks passed.'
