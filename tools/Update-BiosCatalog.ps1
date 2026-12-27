#Requires -Version 7.4
[CmdletBinding(DefaultParameterSetName = 'Add')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Add')][string[]]$Url,
    [Parameter(Mandatory, ParameterSetName = 'Add')][ValidateSet('AM5', 'LGA1700', 'LGA1851')][string]$Socket,
    [Parameter(Mandatory, ParameterSetName = 'Verify')][string]$VerifyAgainst
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$root = Split-Path $PSScriptRoot -Parent
$catalog = Join-Path $root 'catalog'
$domains = [ordered]@{ 'Micro-Star' = 'msi'; 'ASUS' = 'asus'; 'ASRock' = 'asrock'; 'Gigabyte' = 'gigabyte' }
$firstDate = [datetime]'2025-01-01'

dotnet build (Join-Path $root 'src/RigPolice.Probe.Cli') -c Release --nologo -v quiet | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }
$rigprobe = Join-Path $root 'src/RigPolice.Probe.Cli/bin/Release/net10.0/rigprobe.dll'

function Get-ImageIdentity([string]$Address) {
    if ($Address -notmatch '^https://[a-z0-9.-]+\.(msi|asus|asrock|gigabyte)\.com/[^?#]+\.zip$') {
        throw "$Address is not a direct https link to a zip on a vendor site."
    }
    $site = $Matches[1]
    $folder = (New-Item (Join-Path ([IO.Path]::GetTempPath()) "rigprobe-$([guid]::NewGuid())") -ItemType Directory).FullName
    try {
        $zipPath = Join-Path $folder 'download.zip'
        $imagePath = Join-Path $folder 'image.bin'
        $next = [uri]$Address
        for ($redirects = 0; $next; $redirects++) {
            if ($redirects -gt 5) { throw "$Address redirects too many times." }
            if ($next.Scheme -ne 'https' -or -not $next.Host.EndsWith(".$site.com")) { throw "$Address leads to $next." }
            $response = Invoke-WebRequest $next -OutFile $zipPath -PassThru -UserAgent 'rigprobe' -TimeoutSec 600 `
                -MaximumRedirection 0 -SkipHttpErrorCheck -ErrorAction SilentlyContinue
            if (-not $response) { throw "$next did not answer." }
            $location = $response.BaseResponse.Headers.Location
            if ($response.StatusCode -ge 300 -and -not $location) { throw "$next answered $($response.StatusCode)." }
            $next = if ($response.StatusCode -ge 300) { [uri]::new($next, $location) }
        }
        $zip = [IO.Compression.ZipFile]::OpenRead($zipPath)
        try {
            foreach ($entry in $zip.Entries | Where-Object Length -GT 1MB | Where-Object Length -LE 256MB) {
                [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $imagePath, $true)
                $lines = dotnet $rigprobe bios identify $imagePath 2>$null
                if ($LASTEXITCODE -ne 0) { continue }

                $found = @{}
                foreach ($line in $lines) {
                    $name, $value = $line -split ':\s+', 2
                    $found[$name] = $value
                }
                $vendorSite = $domains.Keys | Where-Object { $found.Vendor -like "$_*" } | ForEach-Object { $domains[$_] }
                if ($vendorSite -ne $site) { throw "$Address holds an image of $($found.Vendor)." }
                if ($site -eq 'asrock') {
                    if ([uri]::UnescapeDataString($Address) -notmatch '\(([0-9A-Z.]+)\)ROM\.zip$') { throw "$Address does not state the version." }
                    $found.Version = $Matches[1]
                }
                return [pscustomobject]@{
                    Site = $site; Vendor = $found.Vendor; Model = $found.Model
                    Version = $found.Version; Date = $found.Date; Sha256 = $found.'SHA-256'
                }
            }
        }
        finally { $zip.Dispose() }
        throw "$Address has no image that Probe can identify."
    }
    finally { Remove-Item $folder -Recurse -Force }
}

if ($PSCmdlet.ParameterSetName -eq 'Add') {
    foreach ($address in $Url) {
        $image = Get-ImageIdentity $address
        $date = [datetime]::ParseExact($image.Date, 'MM/dd/yyyy', [cultureinfo]::InvariantCulture)
        if ($date -lt $firstDate) {
            Write-Warning "Skipped $($image.Model) $($image.Version): the catalog starts from $($firstDate.ToString('yyyy-MM-dd'))."
            continue
        }

        $name = ($image.Model.ToLowerInvariant() -replace '[^a-z0-9]+', '-').Trim('-')
        $path = Join-Path $catalog "$($image.Site)/$name.json"
        $images = @()
        if (Test-Path $path) {
            $board = Get-Content $path -Raw | ConvertFrom-Json
            if ($board.socket -ne $Socket) { throw "$path has socket $($board.socket)." }
            $images = @($board.images | Where-Object version -NE $image.Version)
        }
        $images += [pscustomobject]@{ version = $image.Version; date = $image.Date; url = $address; sha256 = $image.Sha256 }
        $images = @($images | Sort-Object { [datetime]::ParseExact($_.date, 'MM/dd/yyyy', [cultureinfo]::InvariantCulture) }, version -Descending)
        New-Item (Split-Path $path) -ItemType Directory -Force | Out-Null
        $json = [ordered]@{ vendor = $image.Vendor; model = $image.Model; socket = $Socket; images = $images } | ConvertTo-Json -Depth 4
        [IO.File]::WriteAllText($path, $json.ReplaceLineEndings("`n") + "`n")
        Write-Host "Saved    $($image.Model) $($image.Version)"
    }
    exit 0
}

$tracked = @(git -C $root -c core.quotePath=false ls-files --stage -- ':(icase)catalog')
if ($LASTEXITCODE -ne 0) { throw 'Cannot list the catalog.' }
$bad = $tracked | Where-Object { $_ -cnotmatch '^100644 [0-9a-f]+ 0\tcatalog/(README\.md|(msi|asus|asrock|gigabyte)/[a-z0-9-]+\.json)$' }
if ($bad) { throw "Unexpected files in the catalog: $($bad -join ', ')." }

$changed = @(git -C $root diff --name-only --no-renames --diff-filter=d $VerifyAgainst -- ':(icase)catalog' ':!catalog/README.md')
if ($LASTEXITCODE -ne 0) { throw "Cannot compare with $VerifyAgainst." }
$failed = 0
foreach ($file in $changed) {
    $board = Get-Content -LiteralPath (Join-Path $root $file) -Raw | ConvertFrom-Json
    $known = @()
    $old = git -C $root show "${VerifyAgainst}:$file" 2>$null
    if ($LASTEXITCODE -eq 0) {
        $before = $old -join "`n" | ConvertFrom-Json
        if ($before.vendor -ceq $board.vendor -and $before.model -ceq $board.model) {
            $known = @($before.images | ForEach-Object { $_ | ConvertTo-Json -Compress })
        }
    }
    foreach ($expected in $board.images) {
        if (($expected | ConvertTo-Json -Compress) -cin $known) { continue }
        try {
            $actual = Get-ImageIdentity $expected.url
            foreach ($pair in @(
                    @('vendor', $board.vendor, $actual.Vendor), @('model', $board.model, $actual.Model),
                    @('version', $expected.version, $actual.Version), @('date', $expected.date, $actual.Date),
                    @('sha256', $expected.sha256, $actual.Sha256))) {
                if ($pair[1] -cne $pair[2]) { throw "$($pair[0]) is '$($pair[1])', but the image has '$($pair[2])'." }
            }
            Write-Host "OK       $file $($expected.version)"
        }
        catch {
            $failed++
            Write-Warning "$file $($expected.version): $_"
        }
    }
}
exit [Math]::Min($failed, 1)
