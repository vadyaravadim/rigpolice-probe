#Requires -Version 7
$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot
$boards = @(Get-Content (Join-Path $root 'boards.json') -Raw | ConvertFrom-Json |
    Where-Object settings -EQ 'verified' | ForEach-Object { "$($_.vendor) $($_.model)" })
if ($boards.Count -eq 0) { throw 'boards.json has no board with verified settings.' }

$count = if ($boards.Count -eq 1) { 'one' } else { $boards.Count }
$noun = if ($boards.Count -eq 1) { 'board' } else { 'boards' }
Write-Output ('Values are verified on {0} {1}: {2}. The file is not code signed, so Windows may show a warning. Please send a board report, even if everything works.' -f $count, $noun, ($boards -join ', '))
