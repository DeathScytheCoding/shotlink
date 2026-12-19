[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Candidate,
    [Parameter(Mandatory)][string] $SignTool,
    [Parameter(Mandatory)][uri] $TimestampUrl
)

$ErrorActionPreference = 'Stop'
if ($TimestampUrl.Scheme -ne 'https' -or $TimestampUrl.UserInfo) { throw 'A trusted HTTPS timestamp URL is required.' }
$exe = (Resolve-Path -LiteralPath (Join-Path $Candidate 'Shotlink.Desktop.exe')).Path
$tool = (Resolve-Path -LiteralPath $SignTool).Path
Import-Module (Join-Path $PSScriptRoot 'ReleaseSigning.psm1') -Force
Invoke-WithReleaseCertificate {
    param($certificate)
    & $tool sign /s My /sha1 $certificate.Thumbprint /fd SHA256 /tr $TimestampUrl.AbsoluteUri /td SHA256 $exe
    if ($LASTEXITCODE -ne 0) { throw 'Executable signing or timestamping failed.' }
    & $tool verify /pa /all /v $exe
    if ($LASTEXITCODE -ne 0) { throw 'Authenticode verification failed.' }
    $signature = Get-AuthenticodeSignature -LiteralPath $exe
    if ($signature.Status -ne 'Valid' -or !$signature.TimeStamperCertificate -or
        $signature.SignerCertificate.Thumbprint -ne $certificate.Thumbprint) {
        throw 'Executable publisher or timestamp verification failed.'
    }
}
