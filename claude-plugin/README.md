# RigPolice Probe

RigPolice Probe reads the BIOS settings, voltages, temperatures and hardware of a Windows PC, saves them as a snapshot, and shows what changed between two snapshots. It cannot change the BIOS or Windows: the user changes settings.

Ask what your BIOS settings and sensors are now, what changed since the last snapshot, or compare two unpacked BIOS files for the same board before updating. A comparison shows what changed, not what caused it.

## What the plugin runs

The plugin starts Probe as a local MCP server with `npx -y rigpolice-probe@<version> mcp`, where the version is fixed in the plugin's `.mcp.json`. It needs Windows on x64 and Node.js. At each start, npx downloads the package `rigpolice-probe` at that version from the npm registry at `registry.npmjs.org`, unless it is already in the npm cache. The package holds one program, `rigprobe.exe`. Probe itself opens no network connection and has no telemetry or update check.

The plugin runs in Claude Code and in Cowork sessions on the user's computer. It does not run in chat on claude.ai or in the mobile apps.

## Requirements

- Only taking a snapshot needs administrator rights. Windows asks each time, and the request may only flash on the taskbar. The program is not code signed, so the request shows an unknown publisher.
- BIOS settings also need the BIOS image of exactly the installed version, unpacked into `%USERPROFILE%\rigprobe\bios`. Probe refuses an image of another version.
- CPU and motherboard sensors need the [PawnIO](https://pawnio.eu) driver. The plugin does not install it; the user installs it with `winget install --id namazso.PawnIO --exact`.

## Data

The tools return motherboard and BIOS versions, memory modules with part numbers, PCI Express devices, displays, sensor readings and decoded BIOS settings. Serial numbers are left out. Probe never shows or saves raw UEFI variables, which can contain password hashes. Snapshots are saved unencrypted in `%USERPROFILE%\rigprobe` and are not deleted by Probe.

Claude receives the answers of the tools and sends them to Anthropic's model. Error messages can contain full paths of files on the PC, which usually include the Windows user name. See the [privacy policy](https://github.com/vadyaravadim/rigpolice-probe/blob/main/PRIVACY.md).

## Limits

Values are verified on one board: MSI MAG B760M MORTAR II (MS-7E13). On other boards the answers say that values were not checked and may be wrong.

Source and releases: [github.com/vadyaravadim/rigpolice-probe](https://github.com/vadyaravadim/rigpolice-probe). Apache License 2.0.
