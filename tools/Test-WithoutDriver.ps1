#Requires -Version 7
$ErrorActionPreference = 'Stop'

$exe = Join-Path (Split-Path $PSScriptRoot) 'artifacts/release/rigprobe-win-x64/rigprobe.exe'
$key = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO'
if (Test-Path $key) { throw 'PawnIO is registered on this PC, so the checks without the driver cannot run.' }

function Test-Snapshot([string]$Warning) {
    $file = Join-Path ([IO.Path]::GetTempPath()) "$(New-Guid).json"
    & $exe snapshot --seconds 1 --output $file
    if ($LASTEXITCODE -ne 0) { throw "rigprobe snapshot: exit code $LASTEXITCODE." }
    $snapshot = Get-Content $file -Raw | ConvertFrom-Json
    if (-not ($snapshot.warnings -like "$Warning*")) { throw "The snapshot does not say: $Warning." }
    $cpu = ($snapshot.sensors | Where-Object name -eq 'CPU Total').device
    $types = ($snapshot.sensors | Where-Object device -eq $cpu).type | Sort-Object -Unique
    if ("$types" -cne 'Load') { throw "Expected only the load of $cpu without the driver, found: $types." }
    Write-Host "OK  $Warning, only the load of $cpu"
}

Test-Snapshot 'The PawnIO driver is not installed'
$output = '' | & $exe init
if ("$output" -notlike '*Install PawnIO?*') { throw "rigprobe init does not offer the driver: $output" }
Write-Host 'OK  rigprobe init offers the driver'

New-Item $key | New-ItemProperty -Name DisplayVersion -Value '2.2.0.0' | Out-Null
try {
    Test-Snapshot 'The PawnIO driver is installed, but CPU temperatures, clocks, voltages and power could not be read'
}
finally { Remove-Item $key }
