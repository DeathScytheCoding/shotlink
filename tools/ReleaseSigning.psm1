function Invoke-WithReleaseCertificate {
    [CmdletBinding()]
    param([Parameter(Mandatory)][scriptblock] $Action)

    $ErrorActionPreference = 'Stop'
    $thumbprint = $env:RELEASE_CERT_THUMBPRINT -replace '\s', ''
    if ($thumbprint -notmatch '^[0-9a-fA-F]{40}$' -or !$env:RELEASE_PFX_BASE64 -or !$env:RELEASE_PFX_PASSWORD) {
        throw 'Protected signing credentials and the expected thumbprint are required.'
    }
    $storePath = "Cert:\CurrentUser\My\$thumbprint"
    if (Test-Path -LiteralPath $storePath) { throw 'The signing certificate already exists in the runner store.' }
    if (!$env:RUNNER_TEMP) { throw 'A dedicated runner temporary directory is required.' }
    $pfx = Join-Path $env:RUNNER_TEMP ([Guid]::NewGuid().ToString('N') + '.pfx')
    $created = $false
    $imported = $false
    try {
        $stream = [IO.File]::Open($pfx, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
        $created = $true
        try {
            $bytes = [Convert]::FromBase64String($env:RELEASE_PFX_BASE64)
            $stream.Write($bytes, 0, $bytes.Length)
            [Array]::Clear($bytes, 0, $bytes.Length)
        } finally { $stream.Dispose() }
        $preview = [Security.Cryptography.X509Certificates.X509CertificateLoader]::LoadPkcs12FromFile(
            $pfx, $env:RELEASE_PFX_PASSWORD, [Security.Cryptography.X509Certificates.X509KeyStorageFlags]::EphemeralKeySet)
        try {
            if ($preview.Thumbprint -ne $thumbprint -or !$preview.HasPrivateKey) {
                throw 'PFX does not contain the expected signing identity.'
            }
        } finally { $preview.Dispose() }
        $password = ConvertTo-SecureString $env:RELEASE_PFX_PASSWORD -AsPlainText -Force
        $certificates = @(Import-PfxCertificate -FilePath $pfx -CertStoreLocation 'Cert:\CurrentUser\My' -Password $password)
        $imported = $true
        $certificate = Get-Item -LiteralPath $storePath
        if (!$certificate.HasPrivateKey -or $certificate.NotAfter -le (Get-Date)) { throw 'Signing certificate is unusable.' }
        & $Action $certificate
    } finally {
        try {
            if ($imported -and (Test-Path -LiteralPath $storePath)) { Remove-Item -LiteralPath $storePath -DeleteKey }
        } finally { if ($created) { [IO.File]::Delete($pfx) } }
    }
}

Export-ModuleMember -Function Invoke-WithReleaseCertificate
