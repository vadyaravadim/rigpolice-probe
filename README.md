# RigPolice Probe: read-only BIOS settings export for Windows

Probe reads your BIOS settings from Windows and saves them to a file, together with voltages, temperatures and PC hardware.
Then it compares two files and lists what changed. It is a free command line tool by
[RigPolice](https://rigpolice.com/?utm_source=github&utm_medium=readme&utm_campaign=rigpolice-probe) for people who tune
their PC, and it works with AI agents too.

**It only reads.** Probe cannot change, unlock or restore a setting. If you are looking for SCEWIN, Probe covers the
export, not the import: see [Probe and SCEWIN](#probe-and-scewin).

**Values are verified on one board: MSI MAG B760M MORTAR II (MS-7E13).** When Probe reads settings on any
other board, it prints a warning, and saved files carry `settingsVerified` and `sensorsVerified`. Tried it on your board?
[Send a board report](https://github.com/vadyaravadim/rigpolice-probe/issues/new?template=board-report.yml),
even if everything works.

**You need** administrator rights to read settings and sensors. BIOS settings also need the BIOS image of exactly the
installed version, from the board vendor. CPU and motherboard sensors need the PawnIO driver. The program is not code
signed yet.

```
> rigprobe bios read E7E13IMS.1C0 --find loadline
Setup > Overclocking > CPU Features > CPU AC LOADLINE = 50
Setup > Overclocking > CPU Features > CPU DC LOADLINE = 110
Setup > Overclocking > DigitALL Power > CPU Loadline Calibration Control = Mode 8 (110)
Setup > Overclocking > DigitALL Power > CPU Loadline Saturation Control = Auto (0)
```

*Real values from the board above, 4 of 17 lines. `E7E13IMS.1C0` is its BIOS image.*

[![Claude Code chat with RigPolice Probe. The user asks: take a snapshot of my pc and tell me if anything looks off. Claude calls rigprobe and answers: nothing is failing, but a few BIOS settings deserve a look, such as a disabled Intel Adaptive Thermal Monitor and 253 W power limits on an i9-14900F. Temperatures, memory speed and PCIe links look good.](https://raw.githubusercontent.com/vadyaravadim/rigpolice-probe/main/assets/ai-chat.png)](#use-with-an-ai-client)

*A real Claude Code session on the board above: the agent takes a snapshot and explains it. See [Use with an AI client](#use-with-an-ai-client).*

## Run

Run this in a regular terminal, not as administrator:

```
winget install --id RigPolice.Probe --exact
```

Then open a new terminal as administrator and run `rigprobe --help`. Before `winget upgrade`, close the AI clients that use
Probe: an upgrade of a running `rigprobe` fails and leaves a broken installation. If that happened, close them and
install again.

Without winget, download `rigprobe-win-x64.zip` from [Releases](https://github.com/vadyaravadim/rigpolice-probe/releases),
unpack it and run `.\rigprobe.exe` in that folder instead of `rigprobe`.

The file is not code signed yet, so Windows may show a warning. To check a downloaded zip, compare
`Get-FileHash rigprobe-win-x64.zip` with `SHA256SUMS.txt` from the same release.

Requires 64-bit Windows booted in UEFI mode. No .NET installation is needed. Some sensors need a driver, see
[Sensors](#sensors).

### Compare before and after

```
rigprobe snapshot <image> --seconds 60 --output before.json
rigprobe snapshot <image> --seconds 60 --output after.json
rigprobe diff before.json after.json
```

A snapshot holds BIOS settings, sensor readings, memory, PCI Express links and displays. The diff lists what changed in
settings and hardware, then CPU and GPU load and the main readings: voltage, power, temperatures and average core
clocks. Add `--all` to see every changed sensor.

This is a real diff of two 10-second snapshots of an idle PC, shortened. No setting was changed between them:

```
BIOS settings
  No changes.

Load, average
  Intel Core i9-14900F
    Load         CPU Total                        22.929 ->      7.756 %       -15.173
  Warning: the load was different, and that alone changes the readings below.

Main sensors, average
  Nuvoton NCT6687D
    Voltage      Vcore                              1.26 ->       1.29 V         +0.03
  Intel Core i9-14900F
    Temperature  CPU Package                        47.6 ->       41.8 °C         -5.8
    Power        CPU Package                        81.5 ->     45.207 W       -36.293
```

On an idle PC a background task alone can move the readings this much, and hide what a setting does. So take both
snapshots under the same load, for at least 60 seconds. A diff shows what changed, not what caused it: noise
and room temperature matter too. Settings are compared only within one BIOS version of one board.

### Use with an AI client

`rigprobe mcp` is a local [MCP](https://modelcontextprotocol.io) server. An AI client can take a snapshot, search BIOS settings,
read sensors and compare snapshots. It cannot change the BIOS or Windows, and Probe itself opens no network connection. The client
does send the answers to its AI model.

For clients that install `.mcpb` bundles, download `rigpolice-probe.mcpb` from
[Releases](https://github.com/vadyaravadim/rigpolice-probe/releases) and open it in the client. For Claude Code, Codex
or Pi, run the command for your client.

Claude Code:

```
claude mcp add --scope user rigprobe -- rigprobe mcp
```

Codex:

```
codex mcp add rigprobe -- rigprobe mcp
```

Pi:

```
pi mcp add rigprobe -- rigprobe mcp
```

Other clients need the same command and argument in their MCP settings. If you use the zip, write the full path of
`rigprobe.exe` after `--` instead of `rigprobe`.

Start the client as usual, not as administrator. Only taking a snapshot needs administrator rights, so Windows asks you
each time. The request may only blink on the taskbar, and it says "Unknown publisher" because the file is not signed yet.
If you refuse, the client gets a command that you can run yourself in PowerShell opened as administrator.

To add BIOS settings to new snapshots, download the image of the installed BIOS version from the board vendor and unpack
it into `%USERPROFILE%\rigprobe\bios`. Probe finds the right file there itself. After a BIOS update, add the new image. For
ASRock boards also add `--allow-unknown-version` after `mcp`, see [Safety](#safety). Snapshots are saved in
`%USERPROFILE%\rigprobe\snapshots`; `--folder <folder>` changes that.

### Sensors

```
rigprobe sensors
```

Each sensor gets a minimum, average and maximum. CPU temperatures, clocks and power and all motherboard sensors
need the [PawnIO](https://pawnio.eu) driver: `winget install --id namazso.PawnIO --exact`. Some anti-cheats have blocked
older versions of it, [FACEIT](https://github.com/Rem0o/FanControl.Releases/issues/4114) among them. Close other monitoring programs: they read the same chips and can disturb each other.

### Memory, PCI Express and displays

```
rigprobe pc
```

Shows the speed the memory runs at, the PCI Express generation and lanes of graphics cards, drives and network cards, and
the refresh rate of each display. Serial numbers are never shown or saved. Needs no driver and no administrator rights.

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

SCEWIN is AMI's utility that exports BIOS settings to a text file and can write them back. Probe is a read-only
alternative to the export.

| | Probe | SCEWIN |
|---|---|---|
| Reads BIOS settings | Yes | Yes |
| Writes BIOS settings | No | Yes |
| Driver for BIOS settings | None | AMI drivers, next to the program |
| BIOS image | Needed, of exactly the installed version | Not needed |
| Settings that the BIOS menu hides | Included | Included |
| Settings and sensors in one file | Yes, in a snapshot; CPU and motherboard sensors need PawnIO | Not checked |
| Compares two files | Yes | Not checked |
| Access for AI agents | Yes, a local MCP server | Not checked |

"Not checked" means that we have not tested it, not that SCEWIN lacks it.

**Choose SCEWIN** if you need to change a setting from Windows, or if you cannot get the BIOS image of your version. A wrong
change can make a PC unstable, so keep the original export.

**Choose Probe** if you only want to look, keep a record or compare before and after, with a tool that cannot write to
the BIOS.

## Questions

### Can I export all BIOS settings from Windows to a file?

Almost all, with `rigprobe bios read <image> --output bios.json`. On the verified board the file has 5784 of the 5795
settings that Probe finds in the image, each with its menu path and current value. See [Limits](#limits) for what is
left out. On ASUS boards the BIOS can also
[save a text file to a USB drive](https://www.asus.com/support/faq/1053878/): press Ctrl+F2 in ASUS User Profile.

### Can I view BIOS settings without restarting?

Yes. Probe reads them while Windows is running. It cannot change them: for that, open the BIOS menu.

### Does it work on MSI, ASUS, Gigabyte and ASRock boards?

Values are confirmed only on the MSI board named at the top. Probe can read the menus in BIOS images from all four
vendors, but that does not prove the values on a real board. Run `rigprobe bios check` first, then compare a few settings
with your BIOS menu.

### Can I load the file back, or move settings to a new BIOS version?

No. Probe has no import, and it does not compare settings across BIOS versions. Use the file as a record.

### Does the MCP server need HWiNFO?

No. Probe reads the sensors itself through LibreHardwareMonitor.

## Safety

Probe never writes to firmware and opens no network connection. If you use it with an AI client, that client sends the
answers to its AI model. Probe refuses an image whose version differs
from the installed BIOS. ASRock images do not state their version, so they need
`--allow-unknown-version`, which checks only the build date.

## Uninstall

Run `winget uninstall --id RigPolice.Probe --exact` in a regular terminal, or delete the folder if you used the zip. Also delete
`%USERPROFILE%\rigprobe` if you used Probe with an AI client. Versions up to 0.1.0-beta.6 also left `%TEMP%\.net\rigprobe`, which you can delete too.
If you installed the PawnIO driver only for Probe, remove it with `winget uninstall --id namazso.PawnIO --exact`.

## Limits

- Motherboard sensors are verified against HWiNFO only on MSI MS-7E13. On other boards their names and values
  come from LibreHardwareMonitor and may be wrong.
- Passwords, texts, dates and ordered lists are not read, and neither are settings that Windows cannot see.
- Settings that the BIOS menu hides are included, so a value may have no effect.
- Made for desktop boards with an AMI BIOS. Values are confirmed on one real board: MSI MAG B760M MORTAR II (MS-7E13).
  Menus are checked on eight BIOS images from ASUS, Gigabyte, ASRock and MSI, for Intel and AMD. For the other seven
  boards, nobody has confirmed the values yet.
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
