# Builds the release archive, the bundle for AI clients, its registry entry, the npm package and the checksums into artifacts/release.
#Requires -Version 7
param([Parameter(Mandatory)][string]$Version)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$release = Join-Path $root 'artifacts/release'
$package = Join-Path $release 'rigprobe-win-x64'

if (Test-Path $release) { Remove-Item $release -Recurse -Force }

dotnet publish (Join-Path $root 'src/RigPolice.Probe.Cli') -c Release -r win-x64 --self-contained `
    -p:PublishSingleFile=true `
    -p:EnableCompressionInSingleFile=true -p:DebugType=none "-p:Version=$Version" -o $package
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Remove-Item (Join-Path $package 'MonoPosixHelper.dll'), (Join-Path $package 'libMonoPosixHelper.dll')
$extra = Get-ChildItem $package -Exclude 'rigprobe.exe'
if ($extra) { throw "Unexpected files beside rigprobe.exe: $($extra.Name -join ', ')." }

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

# Windows PowerShell adds a byte order mark to UTF-8, which JSON readers may refuse.
function Save-Json($Value, [string]$Path) {
    [IO.File]::WriteAllText($Path, ($Value | ConvertTo-Json -Depth 10))
}

$bundle = Join-Path $release 'bundle'
$server = New-Item (Join-Path $bundle 'server') -ItemType Directory
Copy-Item (Join-Path $package 'rigprobe.exe') $server
foreach ($item in 'LICENSE', 'THIRD-PARTY-NOTICES.md', 'licenses') {
    Copy-Item (Join-Path $package $item) $bundle -Recurse
}
Copy-Item (Join-Path $root 'mcpb/icon.png') $bundle
$manifest = Get-Content (Join-Path $root 'mcpb/manifest.json') -Raw | ConvertFrom-Json
$manifest.version = $Version
Save-Json $manifest (Join-Path $bundle 'manifest.json')

$mcpb = Join-Path $release 'rigpolice-probe.mcpb'
Compress-Archive (Join-Path $bundle '*') "$mcpb.zip"
Move-Item "$mcpb.zip" $mcpb

$sums = foreach ($file in $zip, $mcpb) {
    "$((Get-FileHash $file -Algorithm SHA256).Hash.ToLowerInvariant())  $(Split-Path $file -Leaf)"
}
Set-Content (Join-Path $release 'SHA256SUMS.txt') (($sums -join "`n") + "`n") -NoNewline -Encoding ascii

$entry = Get-Content (Join-Path $root 'mcpb/server.json') -Raw | ConvertFrom-Json
$entry.version = $Version
$entry.packages[0].identifier = "https://github.com/vadyaravadim/rigpolice-probe/releases/download/v$Version/rigpolice-probe.mcpb"
$entry.packages[0].fileSha256 = $sums[1].Split(' ')[0]
Save-Json $entry (Join-Path $release 'server.json')

$npm = Join-Path $release 'npm'
Copy-Item $package $npm -Recurse
$packageJson = Get-Content (Join-Path $root 'npm/package.json') -Raw | ConvertFrom-Json
$packageJson.version = $Version
Save-Json $packageJson (Join-Path $npm 'package.json')
npm pack $npm --pack-destination $release
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
