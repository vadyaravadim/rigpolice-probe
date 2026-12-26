$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$version = '8.30.1'
$root = Split-Path $PSScriptRoot
$dir = Join-Path $root "artifacts/tools/gitleaks/$version"
$arch = [Runtime.InteropServices.RuntimeInformation]::OSArchitecture
if ($IsWindows) { $platform = $arch -eq 'Arm64' ? 'windows_arm64' : 'windows_x64'; $ext = 'zip'; $exeName = 'gitleaks.exe' }
elseif ($IsMacOS) { $platform = $arch -eq 'Arm64' ? 'darwin_arm64' : 'darwin_x64'; $ext = 'tar.gz'; $exeName = 'gitleaks' }
else { $platform = $arch -eq 'Arm64' ? 'linux_arm64' : 'linux_x64'; $ext = 'tar.gz'; $exeName = 'gitleaks' }
$hashes = @{
    windows_x64 = 'd29144deff3a68aa93ced33dddf84b7fdc26070add4aa0f4513094c8332afc4e'
    windows_arm64 = 'b95f5e4f5c425cedca7ee203d9afd29597e692c4924a12ed42f970537c72cc0f'
    darwin_x64 = 'dfe101a4db2255fc85120ac7f3d25e4342c3c20cf749f2c20a18081af1952709'
    darwin_arm64 = 'b40ab0ae55c505963e365f271a8d3846efbc170aa17f2607f13df610a9aeb6a5'
    linux_x64 = '551f6fc83ea457d62a0d98237cbad105af8d557003051f41f3e7ca7b3f2470eb'
    linux_arm64 = 'e4a487ee7ccd7d3a7f7ec08657610aa3606637dab924210b3aee62570fb4b080'
}
$archive = "gitleaks_${version}_${platform}.${ext}"
$tmp = Join-Path $dir $archive
$exe = Join-Path $dir $exeName
New-Item $dir -ItemType Directory -Force | Out-Null
if (-not (Test-Path $tmp)) { Invoke-WebRequest -Uri "https://github.com/gitleaks/gitleaks/releases/download/v$version/$archive" -OutFile $tmp }
if ((Get-FileHash $tmp -Algorithm SHA256).Hash.ToLowerInvariant() -ne $hashes[$platform]) { throw 'Wrong gitleaks checksum.' }
if ($IsWindows) { Expand-Archive $tmp $dir -Force } else {
    tar -xzf $tmp -C $dir
    if ($LASTEXITCODE -ne 0) { throw 'Cannot extract gitleaks.' }
}
Write-Output $exe
