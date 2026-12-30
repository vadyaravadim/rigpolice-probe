# Fails on InspectCode warnings. Product.slnx leaves out the tests, so code that only tests use counts as unused.
# The reports in artifacts/inspections/reports are ready for GitHub code scanning.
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

    $reports = Join-Path $output 'reports'
    if (Test-Path $reports) { Remove-Item $reports -Recurse }
    New-Item $reports -ItemType Directory | Out-Null

    $folders = [ordered]@{ 'RigPolice.Probe.slnx' = 'src', 'tests'; 'src/Product.slnx' = 'src' }
    $known = [Collections.Generic.HashSet[string]]::new()
    foreach ($solution in $folders.Keys) {
        $name = Split-Path $solution -LeafBase
        $report = Join-Path $output "$name.sarif"
        if (Test-Path $report) { Remove-Item $report }
        $log = dotnet jb inspectcode $solution --no-build --no-updates --properties:Configuration=Release --severity=WARNING `
            "--output=$report" "--caches-home=$(Join-Path $output 'cache')"
        if ($LASTEXITCODE -ne 0) { throw "InspectCode failed on ${solution}:`n$($log -join "`n")" }

        # InspectCode succeeds even when it cannot load a project.
        $files = git ls-files --cached --others --exclude-standard -- $folders[$solution] | Where-Object { $_ -like '*.cs' -and (Test-Path $_) }
        if ($LASTEXITCODE -ne 0 -or -not $files) { throw 'Cannot list the source files.' }
        $skipped = $files | Where-Object { "Inspecting $(Split-Path $_ -Leaf)" -notin $log.Trim() }
        if ($skipped) { throw "InspectCode did not read these files of ${solution}: $($skipped -join ', ').`n$($log -join "`n")" }

        # GitHub needs paths from the repository root and a category for each report. A problem goes only into the first report.
        $sarif = Get-Content $report -Raw | ConvertFrom-Json -AsHashtable
        $run = $sarif.runs[0]
        $folder = Split-Path (Join-Path $root $solution)
        $run.results = @($run.results | Where-Object {
                $place = $_.locations[0].physicalLocation
                $file = [IO.Path]::GetRelativePath($root, (Join-Path $folder $place.artifactLocation.uri)).Replace('\', '/')
                $place.artifactLocation = @{ uri = $file }
                $known.Add("${file}:$($place.region.startLine):$($place.region.startColumn) $($_.ruleId): $($_.message.text)")
            })
        $run.automationDetails = @{ id = "inspectcode/$name/" }
        $run.Remove('originalUriBaseIds')
        $run.Remove('artifacts')
        [IO.File]::WriteAllText((Join-Path $reports "$name.sarif"), ($sarif | ConvertTo-Json -Depth 100))
    }
}
finally { Pop-Location }

if ($known.Count) { throw "InspectCode found $($known.Count) problem(s):`n$(($known | Sort-Object) -join "`n")" }
Write-Host 'OK  no InspectCode warnings'
