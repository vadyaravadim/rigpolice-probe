# Builds the release archive and its checksum into artifacts/release.
param([Parameter(Mandatory)][string]$Version)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$release = Join-Path $root 'artifacts/release'
$package = Join-Path $release 'rigprobe-win-x64'

if (Test-Path $release) { Remove-Item $release -Recurse -Force }

dotnet publish (Join-Path $root 'src/RigPolice.Probe.Cli') -c Release -r win-x64 --self-contained `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true -p:DebugType=none "-p:Version=$Version" -o $package
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

foreach ($item in 'README.md', 'LICENSE', 'THIRD-PARTY-NOTICES.md', 'licenses') {
    Copy-Item (Join-Path $root $item) $package -Recurse
}

$dotnet = Split-Path (Get-Command dotnet).Source
$notices = New-Item (Join-Path $package 'licenses/dotnet') -ItemType Directory
foreach ($item in 'LICENSE.txt', 'ThirdPartyNotices.txt') {
    Copy-Item (Join-Path $dotnet $item) $notices
}

$zip = "$package.zip"
Compress-Archive $package $zip
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content (Join-Path $release 'SHA256SUMS.txt') "$hash  rigprobe-win-x64.zip" -Encoding ascii
