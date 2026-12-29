[CmdletBinding()]
param([switch]$Publish)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$repo = 'Alooswr/ld-approval-helper'
$exe = Join-Path $root 'build\LdRequest.exe'
if ($Publish) {
    $dirty = git -C "$root" status --porcelain
    if ($LASTEXITCODE -ne 0 -or $dirty) { throw 'Commit and review all changes before publishing.' }
    $head = git -C "$root" rev-parse HEAD
    $upstream = gh api "repos/$repo/commits/main" --jq '.sha'
    if ($LASTEXITCODE -ne 0 -or !$head -or $upstream -ne $head) { throw 'Push the reviewed commit to main first.' }
}
& "$PSScriptRoot\Build.ps1" -Test
$version = [Reflection.AssemblyName]::GetAssemblyName($exe).Version.ToString(3)
$tag = "v$version"
$out = Join-Path $root "dist\$tag"
$null = New-Item -ItemType Directory -Path "$out\skill\ld-approval" -Force
foreach ($item in @('Install.ps1','ld-approval.ps1','README.md','skill\ld-approval\SKILL.md')) {
    Copy-Item -LiteralPath "$root\$item" -Destination "$out\$item" -Force
}
Copy-Item -LiteralPath $exe -Destination "$out\LdRequest.exe" -Force
$hash = (Get-FileHash -LiteralPath "$out\LdRequest.exe" -Algorithm SHA256).Hash.ToLowerInvariant()
$lines = @('ld-approval-helper',$version,$hash)
$body = [string]::Join([char]10,[string[]]$lines)
$key = [Security.Cryptography.CngKey]::Open('LdApprovalHelper.Release.Alooswr')
try {
    $ecdsa = [Security.Cryptography.ECDsaCng]::new($key)
    try {
        $ecdsa.HashAlgorithm = [Security.Cryptography.CngAlgorithm]::Sha256
        $sig = [Convert]::ToBase64String($ecdsa.SignData([Text.Encoding]::ASCII.GetBytes($body)))
    } finally { $ecdsa.Dispose() }
} finally { $key.Dispose() }
[IO.File]::WriteAllText("$out\channel.txt",$body+[char]10+$sig+[char]10,[Text.Encoding]::ASCII)
& "$root\build\Tests.exe" "$out\channel.txt" "$out\LdRequest.exe"
if ($LASTEXITCODE -ne 0) { throw 'Signed update tests failed.' }
# An explicit allowlist keeps local logs, state, documents and build fixtures out.
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zipFile = Join-Path $out 'LdApprovalHelper-win-x64.zip'
$fs = [IO.File]::Open($zipFile,[IO.FileMode]::Create)
try {
    $archive = [IO.Compression.ZipArchive]::new($fs,[IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($part in 'LdRequest.exe','ld-approval.ps1','Install.ps1','README.md','skill/ld-approval/SKILL.md','channel.txt') {
            $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,(Join-Path $out $part),$part)
        }
    } finally { $archive.Dispose() }
} finally { $fs.Dispose() }
$assets = @($zipFile,"$out\LdRequest.exe","$out\channel.txt")
$assets | ForEach-Object {
    (Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash.ToLowerInvariant() + '  ' + [IO.Path]::GetFileName($_)
} | Set-Content -LiteralPath "$out\SHA256SUMS.txt" -Encoding ASCII
Get-Content -LiteralPath "$out\SHA256SUMS.txt"
if ($Publish) {
    $assets += "$out\SHA256SUMS.txt"
    gh release create $tag --repo $repo --target $head --title "LD Approval Helper $tag" --draft --notes-file "$PSScriptRoot\ReleaseNotes.md" @assets
    if ($LASTEXITCODE -ne 0) { throw 'Release upload failed. Inspect drafts before retrying.' }
    gh release edit $tag --repo $repo --draft=false --latest
    if ($LASTEXITCODE -ne 0) { throw 'Draft uploaded. Publication failed.' }
}
