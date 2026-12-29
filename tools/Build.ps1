param([switch]$Test)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$build = Join-Path $root 'build'
$null = New-Item -ItemType Directory -Force -Path $build
$fx = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
$source = @(Get-ChildItem -LiteralPath "$root\src" -Filter '*.cs' -File | ForEach-Object FullName)
$flags = @('/nologo','/target:exe','/platform:x64','/optimize+','/codepage:65001','/warnaserror+',
    "/r:$fx\WPF\UIAutomationClient.dll","/r:$fx\WPF\UIAutomationTypes.dll","/r:$fx\WPF\WindowsBase.dll",
    '/r:System.Web.Extensions.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll')
& "$fx\csc.exe" @flags "/out:$build\LdRequest.exe" @source
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
if ($Test) {
    & "$fx\csc.exe" @flags '/main:Tests' "/out:$build\Tests.exe" @source "$root\tests\Tests.cs"
    if ($LASTEXITCODE -ne 0) { throw 'Test build failed.' }
    & "$build\Tests.exe"
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
}
