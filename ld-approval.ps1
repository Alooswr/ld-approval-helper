[CmdletBinding()]
param(
    [Parameter(Position=0)]
    [ValidateSet('Auto','Check','Prepare','Request','Doctor','Update')]
    [string]$Action='Doctor',
    [Parameter(Position=1)][string]$Path,
    [switch]$Offline
)
$ErrorActionPreference = 'Stop'
$cli = Join-Path $PSScriptRoot 'LdRequest.exe'
$argvList = @($Action.ToLowerInvariant())
if ($Action -in @('Auto','Check','Prepare','Request')) {
    if ([string]::IsNullOrWhiteSpace($Path)) { throw 'Supply a single absolute file path.' }
    $argvList += $Path
} elseif ($Path) { throw 'Doctor and Update take no file argument.' }
if ($Offline) { $argvList += '--offline' }
& $cli @argvList
exit $LASTEXITCODE
