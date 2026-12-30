# Fails on InspectCode warnings. Product.slnx leaves out the tests, so code that only tests use counts as unused.
#Requires -Version 7
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$output = Join-Path $root 'artifacts/inspections'

Push-Location $root
try {
    dotnet tool restore
    if ($LASTEXITCODE -ne 0) { throw 'Cannot restore InspectCode.' }
    dotnet build -c Release
    if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }

    $folders = [ordered]@{ 'RigPolice.Probe.slnx' = 'src', 'tests'; 'src/Product.slnx' = 'src' }
    $found = foreach ($solution in $folders.Keys) {
        $report = Join-Path $output "$(Split-Path $solution -LeafBase).sarif"
        if (Test-Path $report) { Remove-Item $report }
        $log = dotnet jb inspectcode $solution --no-build --no-updates --properties:Configuration=Release --severity=WARNING `
            "--output=$report" "--caches-home=$(Join-Path $output 'cache')"
        if ($LASTEXITCODE -ne 0) { throw "InspectCode failed on ${solution}:`n$($log -join "`n")" }

        # InspectCode succeeds even when it cannot load a project.
        $files = git ls-files --cached --others --exclude-standard -- $folders[$solution] | Where-Object { $_ -like '*.cs' -and (Test-Path $_) }
        if ($LASTEXITCODE -ne 0 -or -not $files) { throw 'Cannot list the source files.' }
        $skipped = $files | Where-Object { "Inspecting $(Split-Path $_ -Leaf)" -notin $log.Trim() }
        if ($skipped) { throw "InspectCode did not read these files of ${solution}: $($skipped -join ', ').`n$($log -join "`n")" }

        $folder = Split-Path (Join-Path $root $solution)
        foreach ($result in (Get-Content $report -Raw | ConvertFrom-Json).runs.results) {
            $place = $result.locations[0].physicalLocation
            $file = [IO.Path]::GetRelativePath($root, (Join-Path $folder $place.artifactLocation.uri))
            "${file}:$($place.region.startLine) $($result.ruleId): $($result.message.text)"
        }
    }
}
finally { Pop-Location }

$found = @($found | Sort-Object -Unique)
if ($found) { throw "InspectCode found $($found.Count) problem(s):`n$($found -join "`n")" }
Write-Host 'OK  no InspectCode warnings'
