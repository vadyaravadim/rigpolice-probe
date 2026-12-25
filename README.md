# RigPolice Probe

Read your BIOS settings from Windows together with voltages, temperatures and clocks, save them to a file and compare
two files. A free, read-only command line tool by
[RigPolice](https://rigpolice.com/?utm_source=github&utm_medium=readme&utm_campaign=rigpolice-probe).

**Beta. Values are verified on one board: MSI MAG B760M MORTAR II (MS-7E13).** When Probe reads settings on any
other board, it prints a warning, and saved files carry `settingsVerified` and `sensorsVerified`. Tried it on your board?
[Send a board report](https://github.com/vadyaravadim/rigpolice-probe/issues/new?template=board-report.yml),
even if everything works.

[![Claude Code chat with RigPolice Probe. The user asks: take a snapshot of my pc and tell me if anything looks off. Claude calls rigprobe and answers: nothing is failing, but a few BIOS settings deserve a look, such as a disabled Intel Adaptive Thermal Monitor and 253 W power limits on an i9-14900F. Temperatures, memory speed and PCIe links look good.](https://raw.githubusercontent.com/vadyaravadim/rigpolice-probe/main/assets/ai-chat.png)](#use-with-an-ai-client)

*A real Claude Code session on the board above: the agent takes a snapshot and explains it. See [Use with an AI client](#use-with-an-ai-client).*

## Run

1. Download `rigprobe-win-x64.zip` from [Releases](https://github.com/vadyaravadim/rigpolice-probe/releases) and unpack it.
2. Open a terminal as administrator in that folder and run `.\rigprobe.exe --help`.

The file is not code signed yet, so Windows may show a warning. To check your download, compare
`Get-FileHash rigprobe-win-x64.zip` with `SHA256SUMS.txt` from the same release.

Requires 64-bit Windows booted in UEFI mode. No .NET installation is needed. Some sensors need a driver, see below.
In the examples `rigprobe` stands for `.\rigprobe.exe`.

### Compare before and after

```
rigprobe snapshot <image> --seconds 60 --output before.json
rigprobe snapshot <image> --seconds 60 --output after.json
rigprobe diff before.json after.json
```

A snapshot holds BIOS settings, sensor readings, memory, PCI Express links and displays. The diff lists what changed in
settings and hardware, then CPU and GPU load and the main readings: voltage, power, temperatures and average core
clocks. Add `--all` to see every changed sensor.

Take both snapshots under the same load, for at least 60 seconds. On an idle PC a background task changes the readings
more than most settings do, so the diff warns when the load was different. It does not prove that a setting caused
a change: noise and room temperature matter too. Settings are compared only within one BIOS version of one board.

### Use with an AI client

`rigprobe mcp` is a local [MCP](https://modelcontextprotocol.io) server. An AI client can take a snapshot, search BIOS settings,
read sensors and compare snapshots. It cannot change anything, and Probe itself opens no network connection. The client
does send the answers to its AI model.

For clients that install `.mcpb` bundles, download `rigpolice-probe.mcpb` from
[Releases](https://github.com/vadyaravadim/rigpolice-probe/releases) and open it in the client. For Claude Code, Codex
or Pi, run one of these:

```
claude mcp add rigprobe -- C:\Tools\rigprobe.exe mcp --folder C:\Tools\snapshots --image C:\Tools\<image>
codex mcp add rigprobe -- C:\Tools\rigprobe.exe mcp --folder C:\Tools\snapshots --image C:\Tools\<image>
pi mcp add rigprobe -- C:\Tools\rigprobe.exe mcp --folder C:\Tools\snapshots --image C:\Tools\<image>
```

Other clients need the same command and arguments in their MCP settings. `--image` adds BIOS settings to new snapshots.

Taking a snapshot needs administrator rights. There are two ways:

- Safest: start the client as usual. When it asks for a snapshot, Probe gives it a command for you to run in PowerShell
  opened as administrator. The snapshot goes into the same folder, and the client reads it from there.
- Start the client as administrator, and it takes snapshots itself. Everything the client runs then has these rights too.

### Sensors

```
rigprobe sensors
```

Each sensor gets a minimum, average and maximum. CPU temperatures, clocks and power and all motherboard sensors
need the [PawnIO](https://pawnio.eu) driver: `winget install --id namazso.PawnIO --exact`. Some anti-cheats have blocked
older versions of it. Close other monitoring programs: they read the same chips and can disturb each other.

### Memory, PCI Express and displays

```
rigprobe pc
```

Shows the speed the memory runs at, the PCI Express generation and lanes of graphics cards, drives and network cards, and
the refresh rate of each display. Serial numbers are never read. Needs no driver and no administrator rights.

### BIOS settings

Check whether Windows can read the settings on your board:

```
rigprobe bios check
```

Read them. Windows returns settings as raw bytes; their names and meanings are only in the BIOS image.
Download the image from the board vendor. It must be exactly the installed version.

```
rigprobe bios read <image> --find loadline
rigprobe bios read <image> --output bios.json
```

| Exit code | Meaning |
|---|---|
| 0 | Success. For `bios check`: the `Setup` variable is readable |
| 1 | Error |
| 2 | `bios check` only: the settings are not visible to Windows |
| 3 | Access denied, usually because administrator rights are required |

## Probe and SCEWIN

SCEWIN is AMI's utility that exports BIOS settings to a text file and can write them back. Probe covers only the
reading half: it exports settings, adds sensor readings and compares two files. It cannot change a setting, so it is
not a replacement if you need to edit hidden options. Reading BIOS settings with Probe needs no driver, but it needs the
BIOS image of the installed version from the board vendor.

## Safety

Probe never writes to firmware and never uses the network. It refuses an image whose version differs
from the installed BIOS. ASRock images do not state their version, so they need
`--allow-unknown-version`, which checks only the build date.

## Uninstall

Delete the folder. Windows may keep unpacked libraries in `%TEMP%\.net\rigprobe`, which you can delete too.
If you installed the PawnIO driver only for Probe, remove it with `winget uninstall --id namazso.PawnIO --exact`.

## Limits

- Motherboard sensors are verified against HWiNFO only on MSI MS-7E13. On other boards their names and values
  come from LibreHardwareMonitor and may be wrong.
- Passwords, texts, dates and ordered lists are not read.
- Settings that the BIOS menu hides are included, so a value may have no effect.
- Works with AMI-based desktop boards. Menus are checked on eight images from ASUS, Gigabyte, ASRock and MSI,
  for Intel and AMD. Values are confirmed on one real board: MSI MAG B760M MORTAR II (MS-7E13).
- On AMD boards the menu may repeat a setting for each CPU family.

## Build and test

Requires the .NET 10 SDK. Run from source with `dotnet run --project src/RigPolice.Probe.Cli --`.

```
dotnet test
```

To include real BIOS images, download them from the vendors first (about 270 MB on disk):

```
powershell -ExecutionPolicy Bypass -File tools/Get-BiosImages.ps1
```

Images and expected results are listed in `tests/RigPolice.Probe.Core.Tests/bios-images.json`.

## License

[Apache 2.0](LICENSE). See also [third-party notices](THIRD-PARTY-NOTICES.md).
