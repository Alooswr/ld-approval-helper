[CmdletBinding()]
param(
    [ValidateSet('Codex','Claude','Both','Cli')][string]$Client='Codex',
    [switch]$EnableAutoRequest
)
$ErrorActionPreference = 'Stop'
$homeDir = Join-Path $env:LOCALAPPDATA 'LdApprovalHelper'
$bin = Join-Path $homeDir 'bin'
$null = New-Item -Path $bin -ItemType Directory -Force
foreach ($file in 'ld-approval.ps1','LdRequest.exe') {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination $bin -Force
}
$codex = if ($env:CODEX_HOME) { $env:CODEX_HOME } else { Join-Path $env:USERPROFILE '.codex' }
$destinations = @()
if ($Client -in @('Codex','Both')) { $destinations += (Join-Path $codex 'skills\ld-approval') }
if ($Client -in @('Claude','Both')) { $destinations += (Join-Path $env:USERPROFILE '.claude\skills\ld-approval') }
foreach ($dir in $destinations) {
    $null = New-Item -Path $dir -ItemType Directory -Force
    Copy-Item -LiteralPath "$PSScriptRoot\skill\ld-approval\SKILL.md" -Destination $dir -Force
}
$marker = Join-Path $homeDir 'auto.enabled'
if ($EnableAutoRequest) {
    Set-Content -LiteralPath $marker -Value 'Enabled by the current Windows user' -Encoding Ascii
} elseif (Test-Path -LiteralPath $marker -PathType Leaf) {
    Remove-Item -LiteralPath $marker
}
Write-Host "Installed for the current user. AI auto-request = $([bool]$EnableAutoRequest)"
& "$bin\LdRequest.exe" doctor --offline
