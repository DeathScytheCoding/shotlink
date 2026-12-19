[CmdletBinding(DefaultParameterSetName = 'Verify')]
param(
    [Parameter(Mandatory)][string] $Manifest,
    [Parameter(Mandatory)][string] $Thumbprint,
    [Parameter(Mandatory, ParameterSetName = 'Sign')][Security.Cryptography.X509Certificates.X509Certificate2] $Certificate,
    [Parameter(Mandatory, ParameterSetName = 'Verify')][switch] $Verify
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Security.Cryptography.Pkcs
$expected = $Thumbprint.Replace(' ', '').ToUpperInvariant()
if ($expected -notmatch '^[0-9A-F]{40}$') { throw 'Invalid certificate thumbprint.' }
$signaturePath = "$Manifest.p7s"
$bytes = [IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $Manifest).Path)
$content = [Security.Cryptography.Pkcs.ContentInfo]::new($bytes)
$cms = [Security.Cryptography.Pkcs.SignedCms]::new($content, $true)

if ($PSCmdlet.ParameterSetName -eq 'Sign') {
    if ($Certificate.Thumbprint -ne $expected -or -not $Certificate.HasPrivateKey) {
        throw 'Signing certificate does not match the expected publisher or lacks a private key.'
    }
    $signer = [Security.Cryptography.Pkcs.CmsSigner]::new($Certificate)
    $signer.DigestAlgorithm = [Security.Cryptography.Oid]::new('2.16.840.1.101.3.4.2.1')
    $cms.ComputeSignature($signer)
    $stream = [IO.File]::Open($signaturePath, [IO.FileMode]::CreateNew)
    try { $encoded = $cms.Encode(); $stream.Write($encoded, 0, $encoded.Length) }
    finally { $stream.Dispose() }
} else {
    $cms.Decode([IO.File]::ReadAllBytes($signaturePath))
    if ($cms.SignerInfos.Count -ne 1 -or $cms.SignerInfos[0].Certificate.Thumbprint -ne $expected) {
        throw 'Manifest signer differs from the expected publisher.'
    }
    # Validate the signature and the certificate chain against the machine trust store.
    $cms.CheckSignature($false)
    if ($cms.SignerInfos[0].DigestAlgorithm.Value -ne '2.16.840.1.101.3.4.2.1') {
        throw 'Manifest signature must use SHA-256.'
    }
    Write-Output 'Release manifest signature and publisher verified.'
}
