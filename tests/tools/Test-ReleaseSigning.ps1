$ErrorActionPreference = 'Stop'
$repository = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$tempParent = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$fixture = Join-Path $tempParent ('shotlink-signing-test-' + [Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($fixture) | Out-Null
try {
    $candidate = Join-Path $fixture 'candidate'
    [IO.Directory]::CreateDirectory((Join-Path $candidate 'nested')) | Out-Null
    [IO.File]::WriteAllText((Join-Path $candidate 'Shotlink.Desktop.exe'), 'fixture executable')
    [IO.File]::WriteAllText((Join-Path $candidate 'nested/data.txt'), 'fixture data')
    $checksums = Join-Path $fixture 'files.csv'
    $zip = Join-Path $fixture 'candidate.zip'
    & "$repository/tools/Write-CandidateChecksums.ps1" -Candidate $candidate -Checksums $checksums
    & "$repository/tools/Package-Candidate.ps1" -Candidate $candidate -Checksums $checksums -ZipPath $zip | Out-Null
    $expanded = Join-Path $fixture 'expanded'
    & "$repository/tools/Expand-VerifiedCandidate.ps1" -ZipPath $zip -Checksums $checksums -Destination $expanded
    $rows = @(Import-Csv $checksums)
    $rows[0].SHA256 = '0' * 64
    $badChecksums = Join-Path $fixture 'bad.csv'
    $rows | Export-Csv $badChecksums -NoTypeInformation
    $rejected = $false
    try { & "$repository/tools/Expand-VerifiedCandidate.ps1" -ZipPath $zip -Checksums $badChecksums -Destination (Join-Path $fixture 'bad-expanded') }
    catch { $rejected = $true }
    if (!$rejected) { throw 'A modified checksum was accepted.' }
    $rows[0].Path = '../escape.exe'
    $rows | Export-Csv $badChecksums -NoTypeInformation
    $rejected = $false
    try { & "$repository/tools/Expand-VerifiedCandidate.ps1" -ZipPath $zip -Checksums $badChecksums -Destination (Join-Path $fixture 'escaped') }
    catch { $rejected = $true }
    if (!$rejected -or (Test-Path (Join-Path $fixture 'escaped'))) { throw 'An unsafe path was accepted.' }

    [IO.File]::WriteAllText((Join-Path $expanded 'Shotlink.Desktop.exe'), 'signed fixture executable')
    $signedChecksums = Join-Path $fixture 'signed.csv'
    & "$repository/tools/Write-CandidateChecksums.ps1" -Candidate $expanded -Checksums $signedChecksums
    & "$repository/tools/Test-SignedCandidateContinuity.ps1" -ReviewedChecksums $checksums -SignedChecksums $signedChecksums
    [IO.File]::WriteAllText((Join-Path $expanded 'nested/data.txt'), 'changed data')
    $changedChecksums = Join-Path $fixture 'changed.csv'
    & "$repository/tools/Write-CandidateChecksums.ps1" -Candidate $expanded -Checksums $changedChecksums
    $rejected = $false
    try { & "$repository/tools/Test-SignedCandidateContinuity.ps1" -ReviewedChecksums $checksums -SignedChecksums $changedChecksums }
    catch { $rejected = $true }
    if (!$rejected) { throw 'A non-executable change during signing was accepted.' }

    $rsa = [Security.Cryptography.RSA]::Create(2048)
    try {
        $request = [Security.Cryptography.X509Certificates.CertificateRequest]::new('CN=Shotlink test only', $rsa,
            [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pkcs1)
        $cert = $request.CreateSelfSigned([DateTimeOffset]::UtcNow.AddMinutes(-1), [DateTimeOffset]::UtcNow.AddHours(1))
        try {
            $manifest = Join-Path $fixture 'manifest.csv'
            [IO.File]::WriteAllText($manifest, 'test manifest')
            & "$repository/tools/Protect-ReleaseManifest.ps1" -Manifest $manifest -Thumbprint $cert.Thumbprint -Certificate $cert
            Add-Type -AssemblyName System.Security.Cryptography.Pkcs
            $cms = [Security.Cryptography.Pkcs.SignedCms]::new(
                [Security.Cryptography.Pkcs.ContentInfo]::new([IO.File]::ReadAllBytes($manifest)), $true)
            $cms.Decode([IO.File]::ReadAllBytes("$manifest.p7s"))
            $cms.CheckSignature($true)
            if ($cms.SignerInfos[0].Certificate.Thumbprint -ne $cert.Thumbprint) { throw 'Unexpected fixture signer.' }
            $rejected = $false
            try { & "$repository/tools/Protect-ReleaseManifest.ps1" -Manifest $manifest -Thumbprint ('0' * 40) -Verify }
            catch { $rejected = $true }
            if (!$rejected) { throw 'An unexpected publisher was accepted.' }
            $rejected = $false
            try { & "$repository/tools/Protect-ReleaseManifest.ps1" -Manifest $manifest -Thumbprint $cert.Thumbprint -Verify }
            catch { $rejected = $true }
            if (!$rejected) { throw 'An untrusted self-signed publisher was accepted.' }
            [IO.File]::WriteAllText($manifest, 'tampered')
            $tampered = [Security.Cryptography.Pkcs.SignedCms]::new(
                [Security.Cryptography.Pkcs.ContentInfo]::new([IO.File]::ReadAllBytes($manifest)), $true)
            $tampered.Decode([IO.File]::ReadAllBytes("$manifest.p7s"))
            $rejected = $false
            try { $tampered.CheckSignature($true) } catch { $rejected = $true }
            if (!$rejected) { throw 'A modified signed payload passed cryptographic verification.' }
            $rejected = $false
            try { & "$repository/tools/Protect-ReleaseManifest.ps1" -Manifest $manifest -Thumbprint $cert.Thumbprint -Verify }
            catch { $rejected = $true }
            if (!$rejected) { throw 'A tampered manifest was accepted.' }
        } finally { $cert.Dispose() }
    } finally { $rsa.Dispose() }
    Write-Output 'Release signing fixture passed.'
} finally {
    $resolved = [IO.Path]::GetFullPath($fixture)
    if ([IO.Path]::GetDirectoryName($resolved).TrimEnd([IO.Path]::DirectorySeparatorChar) -ne $tempParent.TrimEnd([IO.Path]::DirectorySeparatorChar) -or
        ![IO.Path]::GetFileName($resolved).StartsWith('shotlink-signing-test-')) { throw 'Refusing to clean up unexpected fixture path.' }
    if (Test-Path -LiteralPath $resolved) { Remove-Item -LiteralPath $resolved -Recurse -Force }
}
