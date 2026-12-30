#Requires -Version 7
param([Parameter(Mandatory)][string]$Version)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$release = Join-Path $root 'artifacts/release'
$temp = (New-Item (Join-Path ([IO.Path]::GetTempPath()) "rigprobe-$(New-Guid)") -ItemType Directory).FullName

function Assert-Equal($Expected, $Actual, [string]$What) {
    if ($Expected -cne $Actual) { throw "${What}: expected '$Expected', found '$Actual'." }
    Write-Host "OK  $What"
}

function Assert-Version([string]$Actual, [string]$What) { Assert-Equal $Version $Actual.Split('+')[0] $What }

function Read-Answer($Process, [int]$Id) {
    while ($true) {
        $line = $Process.StandardOutput.ReadLineAsync()
        if (-not $line.Wait(30000)) { throw "The MCP server did not answer request $Id in 30 seconds." }
        if ($null -eq $line.Result) { throw "The MCP server stopped before it answered request $Id." }
        $message = $line.Result | ConvertFrom-Json
        if ($message.id -eq $Id) { return $message.result }
    }
}

function Test-McpServer([string]$Command, [string[]]$Arguments, [string[]]$Tools, [string]$What) {
    $start = [Diagnostics.ProcessStartInfo]::new($Command)
    foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
    $start.ArgumentList.Add('--folder')
    $start.ArgumentList.Add((Join-Path $temp 'snapshots'))
    $start.RedirectStandardInput = $start.RedirectStandardOutput = $true
    $process = [Diagnostics.Process]::Start($start)
    try {
        $process.StandardInput.WriteLine('{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"release-check","version":"1"}}}')
        Assert-Version (Read-Answer $process 1).serverInfo.version "version of the MCP server from $What"
        $process.StandardInput.WriteLine('{"jsonrpc":"2.0","method":"notifications/initialized"}')
        $process.StandardInput.WriteLine('{"jsonrpc":"2.0","id":2,"method":"tools/list"}')
        $found = (Read-Answer $process 2).tools.name | Sort-Object
        Assert-Equal (($Tools | Sort-Object) -join ', ') ($found -join ', ') "tools of the MCP server from $What"
        $process.StandardInput.Close()
        if (-not $process.WaitForExit(30000)) { throw 'The MCP server did not stop when the client left.' }
        Assert-Equal 0 $process.ExitCode "exit code of the MCP server from $What"
    }
    finally {
        if (-not $process.HasExited) { $process.Kill($true); $process.WaitForExit() }
        $process.Dispose()
    }
}

try {
    $hashes = @{}
    foreach ($line in Get-Content (Join-Path $release 'SHA256SUMS.txt')) {
        $hash, $name = $line -split '  ', 2
        $hashes[$name] = $hash
        Assert-Equal $hash (Get-FileHash (Join-Path $release $name)).Hash.ToLowerInvariant() "checksum of $name"
        [IO.Compression.ZipFile]::ExtractToDirectory((Join-Path $release $name), (Join-Path $temp $name))
    }

    $exe = Join-Path $temp 'rigprobe-win-x64.zip/rigprobe-win-x64/rigprobe.exe'
    Assert-Version (Get-Item $exe).VersionInfo.ProductVersion 'version of rigprobe.exe'
    & $exe --help | Out-Null
    Assert-Equal 0 $LASTEXITCODE 'rigprobe --help'
    Assert-Equal $Version (& $exe --version) 'rigprobe --version'
    Assert-Equal 0 $LASTEXITCODE 'exit code of rigprobe --version'

    $bundle = Join-Path $temp 'rigpolice-probe.mcpb'
    $manifest = Get-Content (Join-Path $bundle 'manifest.json') -Raw | ConvertFrom-Json
    Assert-Equal $Version $manifest.version 'version of the bundle'
    $config = $manifest.server.mcp_config
    Test-McpServer $config.command.Replace('${__dirname}', $bundle) $config.args $manifest.tools.name 'the bundle'

    $tarball = Join-Path $release "rigpolice-probe-$Version.tgz"
    $npx = (Get-Command npx.cmd).Source
    Test-McpServer $npx @('--yes', '--cache', (Join-Path $temp 'npm-cache'), "--package=$tarball", 'rigprobe', 'mcp') $manifest.tools.name 'the npm package'

    $json = Get-Content (Join-Path $release 'server.json') -Raw
    $entry = $json | ConvertFrom-Json
    $schema = (Invoke-WebRequest $entry.'$schema' -TimeoutSec 30 -MaximumRetryCount 3).Content
    if ($schema -is [byte[]]) { $schema = [Text.Encoding]::UTF8.GetString($schema) }
    if (-not (Test-Json -Json $json -Schema $schema)) { throw 'server.json does not match its schema.' }
    Assert-Equal $Version $entry.version 'version of the registry entry'
    Assert-Equal "$($entry.repository.url)/releases/download/v$Version/rigpolice-probe.mcpb" $entry.packages[0].identifier 'address in the registry entry'
    Assert-Equal $hashes['rigpolice-probe.mcpb'] $entry.packages[0].fileSha256 'checksum in the registry entry'

    $plugin = Join-Path $root 'claude-plugin'
    $listing = Get-Content (Join-Path $plugin '.claude-plugin/plugin.json') -Raw | ConvertFrom-Json
    $servers = (Get-Content (Join-Path $plugin '.mcp.json') -Raw | ConvertFrom-Json).mcpServers
    Assert-Equal "rigpolice-probe@$($listing.version)" $servers.rigprobe.args[1] 'npm package pinned by the Claude plugin'
    if ($Version -cne '0.0.0-ci') { Assert-Equal $Version $listing.version 'version of the Claude plugin' }
    $icons = foreach ($file in (Join-Path $root 'mcpb/icon.png'), (Join-Path $plugin $listing.icon)) {
        (Get-FileHash $file).Hash
    }
    Assert-Equal $icons[0] $icons[1] 'icon of the Claude plugin'
}
finally { Remove-Item $temp -Recurse -Force -ErrorAction SilentlyContinue }
