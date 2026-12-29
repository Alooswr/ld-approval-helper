# Creates a separate non-exportable key under the publisher's Windows account.
$ErrorActionPreference = 'Stop'
$path = Join-Path $PSScriptRoot '..\src\ReleaseKey.cs'
$name = 'LdApprovalHelper.Release.Alooswr'
if ([Security.Cryptography.CngKey]::Exists($name)) {
    $key = [Security.Cryptography.CngKey]::Open($name)
} else {
    if (Test-Path -LiteralPath $path) { throw 'The publisher key already has a pinned identity. Use the original Windows account.' }
    $options = New-Object Security.Cryptography.CngKeyCreationParameters
    $options.ExportPolicy = [Security.Cryptography.CngExportPolicies]::None
    $options.KeyUsage = [Security.Cryptography.CngKeyUsages]::Signing
    $key = [Security.Cryptography.CngKey]::Create([Security.Cryptography.CngAlgorithm]::ECDsaP256,$name,$options)
}
try {
    $publicKey = [Convert]::ToBase64String($key.Export([Security.Cryptography.CngKeyBlobFormat]::EccPublicBlob))
    $line = 'internal static class ReleaseKey { public const string Public = "' + $publicKey + '"; }'
    if ((Test-Path -LiteralPath $path) -and (Get-Content -LiteralPath $path -Raw).Trim() -cne $line) { throw 'Wrong publisher identity.' }
    Set-Content -LiteralPath $path -Value $line -Encoding Ascii
    Write-Output ('Public key pinned. Private key export policy = ' + $key.ExportPolicy)
} finally { $key.Dispose() }
