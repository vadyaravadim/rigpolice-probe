<#
.SYNOPSIS
Downloads the BIOS images used by the tests, straight from the board vendors, into firmware/images.
The images are copyrighted, so they are never committed. Nothing is flashed or executed.
#>
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue' # The progress bar makes downloads very slow in Windows PowerShell.

$root = Split-Path $PSScriptRoot -Parent
$target = Join-Path $root 'firmware/images'
$list = Get-Content (Join-Path $root 'tests/RigPolice.Probe.Core.Tests/bios-images.json') -Raw | ConvertFrom-Json

New-Item $target -ItemType Directory -Force | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem
$failed = 0

foreach ($image in $list) {
    $path = Join-Path $target $image.file
    if ((Test-Path $path) -and (Get-FileHash $path).Hash -eq $image.sha256) {
        Write-Host "OK       $($image.board)"
        continue
    }

    $zipPath = [IO.Path]::GetTempFileName()
    try {
        Invoke-WebRequest $image.url -OutFile $zipPath -UseBasicParsing
        $zip = [IO.Compression.ZipFile]::OpenRead($zipPath)
        try {
            $entry = $zip.Entries | Where-Object Name -eq $image.file | Select-Object -First 1
            if (-not $entry) { throw "$($image.file) is not in the archive." }
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $path, $true)
        }
        finally { $zip.Dispose() }

        if ((Get-FileHash $path).Hash -ne $image.sha256) {
            Remove-Item $path
            throw 'The checksum does not match.'
        }
        Write-Host "Saved    $($image.board)"
    }
    catch {
        $failed++
        Write-Warning "$($image.board): $_"
    }
    finally { Remove-Item $zipPath -ErrorAction SilentlyContinue }
}

exit $failed
