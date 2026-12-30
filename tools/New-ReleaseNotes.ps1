#Requires -Version 7
$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot
$readme = Get-Content (Join-Path $root 'README.md') -Raw
$claim = [regex]::Match($readme, '\*\*(Values are verified on [^*]+)\.\*\*')
if (-not $claim.Success) { throw 'README.md does not state which boards have verified values.' }

Write-Output "$($claim.Groups[1].Value). The file is not code signed, so Windows may show a warning. Please send a board report, even if everything works."
