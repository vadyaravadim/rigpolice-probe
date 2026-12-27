$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
git -C $root config core.hooksPath .githooks
if ($LASTEXITCODE -ne 0) { throw 'Cannot set hooks path.' }
& (Join-Path $root 'tools/Get-Gitleaks.ps1') | Out-Null
Write-Output 'Development gates installed.'
