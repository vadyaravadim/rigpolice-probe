#Requires -Version 7
param([Parameter(Mandatory)][string]$Path)

$ErrorActionPreference = 'Stop'
$files = @(Get-ChildItem $Path -Recurse -Filter *.sarif)
if ($files.Count -eq 0) { throw "No SARIF file was found in $Path." }

$alerts = 0
foreach ($file in $files) {
    $sarif = Get-Content $file.FullName -Raw | ConvertFrom-Json
    foreach ($run in $sarif.runs) {
        if ($run.results) { $alerts += $run.results.Count }
    }
}
if ($alerts -gt 0) { throw "CodeQL found $alerts alert(s)." }
Write-Host "OK  $($files.Count) SARIF file(s), no CodeQL alerts"
