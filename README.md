<div align="center">

# RigPolice Probe: read-only BIOS settings export for Windows

**Read your BIOS settings without restarting. See what changed between two snapshots.**

Probe reads your BIOS settings from Windows and saves them to a file, together with voltages, temperatures and PC hardware.
Then it compares two files and lists what changed.
A free command line tool by [RigPolice](https://rigpolice.com/?utm_source=github&utm_medium=readme&utm_campaign=rigpolice-probe) for people who tune their PC. It works with AI agents too.

[![ci](https://img.shields.io/github/actions/workflow/status/vadyaravadim/rigpolice-probe/ci.yml?branch=main&label=ci&logo=github)](https://github.com/vadyaravadim/rigpolice-probe/actions/workflows/ci.yml)
[![License: Apache 2.0](https://img.shields.io/badge/license-Apache%202.0-blue.svg)](LICENSE)
[![Windows x64](https://img.shields.io/badge/Windows-x64-0078D4?logo=windows)](#run)
[![MCP server](https://img.shields.io/badge/MCP-server-6da3ff?logo=modelcontextprotocol&logoColor=white)](#use-with-an-ai-client)
[![Latest release](https://img.shields.io/github/v/release/vadyaravadim/rigpolice-probe)](https://github.com/vadyaravadim/rigpolice-probe/releases)
[![GitHub Stars](https://img.shields.io/github/stars/vadyaravadim/rigpolice-probe?style=social)](https://github.com/vadyaravadim/rigpolice-probe/stargazers)

**[Read the short guide and see the checked motherboards →](https://rigpolice.com/system/bios-settings-reader/?utm_source=github&utm_medium=readme&utm_campaign=rigpolice-probe)**

If it is useful to you, a [⭐ on GitHub](https://github.com/vadyaravadim/rigpolice-probe) helps other people who tune their PC find it.

</div>

---

**It only reads settings.** Probe cannot change, unlock or restore them. If you are looking for SCEWIN, Probe covers the
export, not the import: see [Probe and SCEWIN](#probe-and-scewin).

**Values are verified on one board: MSI MAG B760M MORTAR II (MS-7E13).** When Probe reads settings on any
other board, it prints a warning, and saved files carry `settingsVerified` and `sensorsVerified`. Tried it on your board?
[Send a board report](https://github.com/vadyaravadim/rigpolice-probe/blob/main/docs/board-report.md),
even if everything works. Checked boards are listed in [boards.json](https://github.com/vadyaravadim/rigpolice-probe/blob/main/boards.json).

**You need** administrator rights to read settings and sensors. BIOS settings also need the BIOS image of exactly the
installed version. `rigprobe snapshot` offers to open the right vendor page in your browser and finds the downloaded file. CPU and motherboard sensors
need the PawnIO driver, which `snapshot` also offers to install. The program is not code signed yet.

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

Choose the easiest way for you:

| You use | What to do |
|---|---|
| Claude Desktop | Download [rigpolice-probe.mcpb](https://github.com/vadyaravadim/rigpolice-probe/releases/latest/download/rigpolice-probe.mcpb) and open it in Claude. Node.js is not needed. |
| Claude Code, Codex or another AI client | Install [Node.js](https://nodejs.org) and run [one command](#use-with-an-ai-client). Probe downloads and updates itself through npm. |
| A terminal, with Node.js | Open a terminal as administrator and run `npx -y rigpolice-probe@latest snapshot`. |
| A terminal, without Node.js | Download [rigprobe-win-x64.zip](https://github.com/vadyaravadim/rigpolice-probe/releases/latest/download/rigprobe-win-x64.zip), unpack it, open a terminal as administrator in that folder and run `.\rigprobe.exe snapshot`. |

The examples below say `rigprobe`. With npx, type `npx -y rigpolice-probe@latest` instead, and with the zip `.\rigprobe.exe`.

The links and `@latest` give the latest stable version. All versions are on the [Releases](https://github.com/vadyaravadim/rigpolice-probe/releases) page.

winget can install Probe only after Microsoft accepts [the package](https://github.com/microsoft/winget-pkgs/pull/517558).
To check, run `winget search --id RigPolice.Probe --exact`. If it finds Probe, run this in a regular terminal, not as
administrator:

```
winget install --id RigPolice.Probe --exact
```

Then open a new terminal as administrator and run `rigprobe --help`. Before `winget upgrade`, close the AI clients that use
Probe: an upgrade of a running `rigprobe` fails and leaves a broken installation. If that happened, close them and
install again.

The program is not code signed yet, so Windows may show a warning. To check a downloaded zip, compare
`Get-FileHash rigprobe-win-x64.zip` with `SHA256SUMS.txt` from the same release.

Requires 64-bit Windows booted in UEFI mode. No .NET installation is needed. Some sensors need a driver, see
[Sensors](#sensors).

### Compare before and after

```
rigprobe snapshot --seconds 60
rigprobe snapshot --seconds 60
rigprobe diff
```

Run `snapshot` in a terminal opened as administrator. It reads the board model and BIOS version and looks for a matching image in
`%USERPROFILE%\rigprobe\bios`. If there is none and you answer `y`, it opens the vendor site in your browser. When the download
is finished, press Enter: Probe finds the zip in your Downloads folder, checks it and copies the image. The zip stays where it is.
If a direct link no longer works, use the support page that Probe shows next to it.
If you answer `n`, `snapshot` saves everything except BIOS settings.
If the PawnIO driver is not installed, `snapshot` also offers to install it with winget: [CPU and motherboard sensors](#sensors) need it.

To prepare the image and the driver without taking a snapshot, for example for an [AI client](#use-with-an-ai-client), run `rigprobe init`.

Change a setting and reboot between the two snapshots. They are saved in `%USERPROFILE%\rigprobe\snapshots`, and `diff`
compares the last two. Snapshots taken by an AI client in that folder count too.

| Installed BIOS version | What Probe opens | What it checks |
|---|---|---|
| In the [catalog](catalog/README.md) | The file itself | Build date and SHA-256 |
| Other MSI and ASUS | The support page of the board | Board, version and build date |
| Other Gigabyte | The download center: search for your board | Board, version and build date |
| Other ASRock | The BIOS search page | Board and build date only, so add `--allow-unknown-version`, see [Safety](#safety) |

You can [add a BIOS version to the catalog](catalog/README.md#add-a-bios-version).

To choose the files yourself, use `rigprobe snapshot <image> --output before.json` and `rigprobe diff before.json after.json`.
`snapshot` does not replace an existing file.
With `<image>`, `snapshot` asks no questions.

A snapshot holds BIOS settings, sensor readings, memory, PCI Express links and displays. If a part of the BIOS image could not
be read or the PawnIO driver is missing, the snapshot says so in `warnings`. The diff lists what changed in
settings and hardware, then CPU and GPU load and the main readings: voltage, power, temperatures and average core
clocks. Run `rigprobe diff --all` to see every changed sensor.

For numeric CPU power limits (PL1, PL2 or PPT) and CPU core voltage settings, Probe can show
a related sensor average next to the changed setting. It uses a single CPU identified by its
CPU Total load sensor and requires an unambiguous reading with matching device, type and unit.
The sensor must match in both snapshots. Voltage links require Core (SVI2 TFN) telemetry;
Intel CPU Core uses the same register field as VID, not an independent Vcore reading.
The average may be unchanged. It is not the applied
limit or proof of a setting's effect. MCP exposes this context as `relatedMeasurement` in
`find_settings` and `compare_snapshots`. Missing or ambiguous readings are omitted.

For example, these **synthetic snapshots** show why an unchanged setting can still be worth checking after an update:

```text
[High] CPU > Power Limit 1
  Configured: Auto (0) -> Auto (0)
  Default: 125 -> 253
  Related average (Processor, CPU Package): 75 -> 83 W

Intel RAPL, programmed package limits (effective limits unknown)
  PL1: 125 W (enabled) -> 253 W (enabled)
```

The saved choice stayed on Auto. The firmware default and the programmed limit both changed.
The average is what the CPU drew during each measurement, not a way to determine the limit.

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
and room temperature matter too.

To compare BIOS versions, take each snapshot with the image for the installed version. Run the same
`rigprobe diff before.json after.json` command. The first file is always the baseline. Probe reads the board and
BIOS versions from the files, not their names. It does not need the images again.

Within one BIOS, Probe compares storage locations. Across versions of the same vendor and model, it matches
configured settings by name and type, not address. **High** means a nonempty menu path also matches.
For repeated names, a match needs a full path that is unique on both sides, or unique within one BIOS variable: AM5 images
repeat the AMD menus for each processor family, each in its own variable. One name can therefore appear several times in a report.
**Medium** means matching help text supports a match without the same menu path. Both are estimates.
For choices, Probe compares labels rather than numeric codes. A renamed option can therefore appear as a change
even when its code is the same. Ambiguous or incompatible entries appear under
**Uncertain**, and names found on only one side under **Unmatched**. Neither counts as a change.
These categories count individual entries, not pairs.

New snapshots include static firmware defaults from the BIOS image when available: the stored standard defaults
(`StdDefaults`) first, then the BIOS menu definitions (IFR).
`Default` is the standard profile; `Manufacturing default` is a separate factory profile. Neither is the
configured value. Probe reports changes to either profile even when the configured setting stays on `Auto`.
For example, a comparison might show:

```
  [High] Setup > CPU Lite Load
    Configured: Auto (0) -> Auto (0)
    Default: Mode 12 (12) -> Mode 16 (16)
```

Older snapshots still work, but Probe 0.2.0 and earlier read defaults only from the menu definitions. A few defaults can
therefore appear as changed next to a newer snapshot, even on the same BIOS. A default that is missing from the image,
or that only a firmware expression defines, is unknown, not zero. Probe compares only defaults known on both sides. The BIOS can override these defaults at runtime:
they do not tell you what `Auto` applied. Sensor readings are separate measurements.

### Share your settings on a forum

```
rigprobe snapshot
rigprobe report --link
```

This prints a link to a short report of the last snapshot, so you can post it with a question instead of a stack of BIOS
photos. It also prints the link as Markdown and BBCode. The report shows the board, CPU, graphics card, memory, main sensor
readings and changed settings from the overclocking menu, or from all menus if none are there. It also says how many settings
changed in total.

The whole report is inside the link, after `#`. Probe sends nothing, and browsers do not send that part to the server:
rigpolice.com only has the page that draws it. Anyone with the link can read the report, and you cannot take it back.
Anyone can also edit a link, so a report is not proof of the values in it.

For the full report, make a file:

```
rigprobe report --html
```

It saves one web page, `%USERPROFILE%\rigprobe\report.html`. It shows the board, hardware, main sensor readings, BIOS settings that differ from the default and a
searchable list of all settings. The page works offline and loads nothing from the internet. If the forum does not accept
`.html` files, attach it in a zip or take a screenshot of the top part. To choose the files yourself, use
`rigprobe report --html before.json --output before.html` or `rigprobe report --link before.json`.

Neither has serial numbers, but look through the report before you share it: it lists your hardware and BIOS settings.

### Use with an AI client

`rigprobe mcp` is a local [MCP](https://modelcontextprotocol.io) server. An AI client can take a snapshot, search BIOS settings,
read sensors and compare snapshots. It cannot change the BIOS or Windows, and Probe itself opens no network connection. The client
does send the answers to its AI model.

**Claude Desktop** and other clients that install `.mcpb` bundles: download
[rigpolice-probe.mcpb](https://github.com/vadyaravadim/rigpolice-probe/releases/latest/download/rigpolice-probe.mcpb) and open it in the client. Node.js is not needed.

**Other clients:** install [Node.js](https://nodejs.org) and run the line for your client. The client downloads Probe from npm and
updates it when it starts.

| Client | Command |
|---|---|
| Claude Code | `claude mcp add --scope user rigprobe -- npx -y rigpolice-probe@latest mcp` |
| Codex and ChatGPT desktop | `codex mcp add rigprobe -- npx -y rigpolice-probe@latest mcp` |
| Google Antigravity | `agy mcp add rigprobe -- npx -y rigpolice-probe@latest mcp` |
| opencode | `opencode mcp add rigprobe --global -- npx -y rigpolice-probe@latest mcp` |
| Pi | `pi mcp add rigprobe -- npx -y rigpolice-probe@latest mcp` |

Without the Codex CLI, open Settings > MCP servers > Add server in ChatGPT, choose STDIO, enter the command `npx` and the
arguments `-y`, `rigpolice-probe@latest` and `mcp`, save and select Restart. Other clients need the same command and arguments in their
MCP settings.

**Without Node.js:** write `rigprobe` instead of `npx -y rigpolice-probe@latest` if you installed Probe with winget, or the full
path of `rigprobe.exe` if you use the zip.

Start the client as usual, not as administrator. Only taking a snapshot needs administrator rights, so Windows asks you
each time. The request may only blink on the taskbar, and it says "Unknown publisher" because the file is not signed yet.
If you refuse, the client gets a command that you can run yourself in PowerShell opened as administrator.

Several clients can use Probe at the same time, but only one measurement runs on the PC at once. A `snapshot` or `sensors` started
during another one, from a client or a terminal, fails at once without asking for administrator rights.

To add BIOS settings to new snapshots, run `rigprobe init`, or download the image of the installed BIOS version from the
board vendor and unpack it into `%USERPROFILE%\rigprobe\bios`. Probe finds the right file there itself. After a BIOS update, add the new image. For
ASRock BIOS versions that are not in the catalog also add `--allow-unknown-version` after `mcp`, as in `rigprobe mcp --allow-unknown-version`, see [Safety](#safety). Snapshots are saved in
`%USERPROFILE%\rigprobe\snapshots`; `rigprobe mcp --folder <folder>` changes that.

**What to ask.** Probe only reads, so the agent measures and explains, and you change settings yourself. Three useful workflows:

- **Find problems.** Ask *"take a snapshot of my PC and tell me if anything looks off."* The agent reads settings, sensors and hardware and points out what deserves a look: a disabled thermal monitor, high power limits, hot temperatures, memory speed or PCI Express links.

- **Tune hardware.** Ask for a snapshot while a stress test runs, change one BIOS setting and reboot, then ask for another snapshot under the same load and *"compare the two snapshots and show what changed."* Change one setting at a time and keep the load the same for at least 60 seconds. A diff shows what changed, not what caused it: background load alone moves the readings.

- **Compare BIOS versions.** Take a snapshot on the old BIOS, update, add the new BIOS image and take another snapshot, then ask *"compare my snapshots from before and after the update."* The agent lists settings and firmware defaults that changed between versions. To compare two BIOS files without installing either, see [Compare BIOS files before updating](#compare-bios-files-before-updating).

On boards other than the verified one the agent says the values were not checked; see [Limits](#limits).

### Sensors

```
rigprobe sensors
```

Each sensor gets a minimum, average and maximum. CPU temperatures, clocks and power and all motherboard sensors
need the [PawnIO](https://pawnio.eu) driver. `rigprobe snapshot` offers to install it, or run `winget install --id namazso.PawnIO --exact`.
Close other monitoring programs: they read the same chips and can disturb each other.

### Intel CPU power limits

Run `rigprobe power-limits` as administrator with PawnIO on Intel Raptor Lake (family 6, models B7, BA, BF).
It reads only the RAPL units (MSR 0x606) and package limits (MSR 0x610). PL1 and PL2 are programmed
values in watts. Each has an enable bit. Tau is the PL1 time window in seconds. A disabled limit does
not enforce the displayed value. Other limits may apply even when both are enabled.

Full snapshots store these readings in the optional `intelRapl` section. Missing means unknown.
When both files contain limits and identify the same board vendor and model, `diff` and MCP
`compare_snapshots` show the two programmed states separately from BIOS changes and measured power.
MCP returns `intelRapl.before`, `intelRapl.after` and `intelRapl.changed`, even when BIOS settings
are unchanged or absent. These registers alone do not establish the effective limit.
Changed settings keep their raw values; documented units or Auto appear alongside them in the CLI
and in the optional MCP fields `configuredBefore` and `configuredAfter`.

### Memory, PCI Express and displays

```
rigprobe pc
```

Shows the speed the memory runs at, the PCI Express generation and lanes of graphics cards, drives and network cards, the
version and date of the driver of each, and the refresh rate of each display. Serial numbers are never shown or saved. Needs no driver and no administrator rights.

### Compare BIOS files before updating

```
rigprobe bios diff E7E13IMS.1B0 E7E13IMS.1C0
```

Pass two unpacked BIOS images for the same motherboard, older file first. Neither version needs to be installed.
Probe reads only the two files. It does not flash the board, read UEFI variables or require a driver.
It compares static standard and manufacturing defaults using the same High and Medium matching rules as
snapshot comparisons. It counts uncertain and unmatched entries separately and skips unknown defaults.
It cannot tell what settings you have saved or what the firmware will apply.

**With an AI client**, put both unpacked files in `%USERPROFILE%\rigprobe\bios` and ask
*"Compare E7E13IMS.1B0 with E7E13IMS.1C0 before I update. Which defaults and menu options changed?"*
The MCP tool `compare_bios_images` takes `before` and `after` relative to that folder, including subfolders
such as `7E13v1B/E7E13IMS.1B0`. Use the actual file names, not absolute paths or links.
It returns up to 50 changed defaults and 50 menu changes per call. If either total is larger,
use `skip: 50`, then `skip: 100`, and so on. The totals cover both complete files.

For example, comparing the MSI MS-7E13 images above gave this result (shortened):

```text
Compared: 4054 standard, 2174 manufacturing defaults.
Uncertain entries: 3038. Unmatched entries: 1.
Changed settings: 1
  [High] Setup > Chipset > System Agent (SA) Configuration > Control Iommu Pre-boot Behavior
    Default: Enable IOMMU during boot (1) -> Auto (2)
```

In the Overclocking menu the same stored option is labelled `Compatible Mode` in the newer image.
Neither label tells you whether IOMMU is active after boot.

The report also lists added and removed menu entries, probable renames, changes to option labels or codes,
and edits to help text. A probable rename needs a unique candidate in both directions in the same menu,
of the same type, with matching nonempty help or a shared setting matched with High confidence.
Probable renames are not counted as default changes.

**Aliases** are different menu entries for the same storage location within one image. Probe shows the
before and after groups whose membership changed. A new menu entry need not be a new stored setting.
The default counts exclude duplicate pairs of storage locations. Addresses alone never match two versions.

Probe looks for embedded SMBIOS tables in AMI images. The reported model and version are the strings in
those tables, which may differ from the vendor's release name, especially on ASRock. It stops if it cannot
identify a single board in each file, the manufacturers or models differ, or no defaults can be compared.
A matching model does not certify that an update is safe for your board revision.

### BIOS settings

Check whether Windows can read the settings on your board:

```
rigprobe bios check
```

Read them. Windows returns settings as raw bytes; their names and meanings are only in the BIOS image.
Get the image with `rigprobe init` or from the board vendor. It must be exactly the installed version.

```
rigprobe bios read <image> --find loadline
rigprobe bios read <image> --output bios.json
```

Without `<image>`, versions after 0.2.0 use the one in `%USERPROFILE%\rigprobe\bios`.

`bios read` and MCP `find_settings` keep the raw value and can also show a configured value
using the units in that menu entry. For example, 50 in hundredths of a milliohm is 0.50 mΩ.
Probe recognizes electrical units in brackets or parentheses, selected English descriptions of
increments and millivolt ranges, and explicit zero-as-Auto instructions. An option label takes
precedence. Entries without clear units stay raw, even if a different menu uses the same address.
MCP includes the text used for the conversion in `configured.source`. Neither the displayed
value nor a group of similar settings establishes which setting the firmware actually applied.

| Exit code | Meaning |
|---|---|
| 0 | Success. For `bios check`: the `Setup` variable is readable |
| 1 | Error |
| 2 | `bios check` only: the settings are not visible to Windows |
| 3 | Access denied, usually because administrator rights are required |

### Send a board report

Follow the [step-by-step guide with screenshots](https://github.com/vadyaravadim/rigpolice-probe/blob/main/docs/board-report.md). In short:

```
rigprobe report
```

Like `snapshot`, it uses the image in `%USERPROFILE%\rigprobe\bios` and offers to open the vendor site if the image is missing. The
report is saved to `%USERPROFILE%\rigprobe\report.txt`. To choose the files yourself, use `rigprobe report <image> --output report.txt`.

This picks up to ten familiar settings, such as XMP, fan control and power limits, and puts the ones that differ from the
default first. Restart into the BIOS menu and compare any five that you can find there. If a value is wrong, that one is enough. Probe cannot tell which settings
your menu hides, so skip the ones you do not see.

After the restart, open `report-form.html`, which is next to the text file (version 0.2.0 saves only the text file). Both files have a link to the GitHub form with your board, BIOS and Probe versions, the settings and the output of
`bios check` filled in. If that output is too long for a link, Probe prints it for you to paste. You add what the BIOS
menu shows and submit the report yourself. It has no serial numbers, but it is public and shows your GitHub username.
Probe sends nothing: opening the link passes its contents to GitHub.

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
with your BIOS menu: [`rigprobe report`](#send-a-board-report) suggests which ones.

### Can I load the file back, or move settings to a new BIOS version?

No. Probe can compare saved settings across BIOS versions, but it cannot import or apply them.

### Does the MCP server need HWiNFO?

No. Probe reads the sensors itself through LibreHardwareMonitor.

## Safety

Probe never writes to firmware and opens no network connection. If you agree, `rigprobe init`, `rigprobe snapshot` and `rigprobe report` open the
vendor site in your browser, and the browser downloads the file. Probe does not check the vendor's signature. If you agree, `rigprobe init` and `rigprobe snapshot` also start
winget, which downloads and installs the PawnIO driver. If you start Probe with npx, npm downloads Probe itself. If you use Probe with an AI client, that client sends the
answers to its AI model. Probe refuses an image for another board or BIOS version. ASRock images do not state their version, so an image
that is not in the catalog needs `--allow-unknown-version`: then Probe checks only the board and build date.
If the image or the PC does not state its board model, this option is needed too, and then Probe checks only the build date.

## Update

Your snapshots and AI client settings stay. Update the way you installed:

- **npx:** close all AI clients that use Probe and start them again. This works for settings with `@latest` or `@beta`.
- **winget:** close the AI clients that use Probe, then run `winget upgrade --id RigPolice.Probe --exact` in a regular terminal.
- **`.mcpb` bundle:** download the new `rigpolice-probe.mcpb` from
  [Releases](https://github.com/vadyaravadim/rigpolice-probe/releases) and open it in the client.
- **zip:** close the AI clients that use Probe, then unpack the new zip over the same folder.

## Try the beta

Betas get new features first and may have errors. With [Node.js](https://nodejs.org), take the npx command for your client from
[Use with an AI client](#use-with-an-ai-client) and write `@beta` instead of `@latest`. If you have already added Probe, remove its
`rigprobe` entry from the client first.

To get the next beta, close all AI clients that use Probe and start them again. A newer stable version also reaches `@beta`. To leave
the beta, change `@beta` to `@latest` in the settings of the client.

Without Node.js, download the `.mcpb` bundle or the zip from the
[Releases](https://github.com/vadyaravadim/rigpolice-probe/releases) page. Betas are marked Pre-release there. Take one only if it is
newer than the latest stable release.

If something does not work, [open an issue](https://github.com/vadyaravadim/rigpolice-probe/issues/new/choose) with your Probe
version, board model, AI client and the error text. `npx -y rigpolice-probe@beta --version` prints the version that `@beta` gives, and
with the zip `.\rigprobe.exe --version` prints yours.

## Uninstall

Run `winget uninstall --id RigPolice.Probe --exact` in a regular terminal, or delete the folder if you used the zip.
If you used npx, remove `rigprobe` from your AI client, close the client and delete `%LOCALAPPDATA%\npm-cache\_npx`, where npx keeps
downloaded programs. It downloads the others again when you need them. Also delete
`%USERPROFILE%\rigprobe`, which holds your snapshots, reports and BIOS images. Versions up to 0.1.0-beta.6 also left `%TEMP%\.net\rigprobe`, which you can delete too.
If you installed the PawnIO driver only for Probe, remove it with `winget uninstall --id namazso.PawnIO --exact`.

## Limits

- Motherboard sensors are verified against HWiNFO only on MSI MS-7E13. On other boards their names and values
  come from LibreHardwareMonitor and may be wrong.
- Sensors are read about once a second. Drives are read only before and after the measurement, because reading them is slow.
  Their temperatures are from the end, their rates and activity are averages over the whole measurement, and none of them has a peak. A snapshot saves the real duration and the number of samples in `timing`.
- Passwords, texts, dates and ordered lists are not read, and neither are settings that Windows cannot see.
- Settings that the BIOS menu hides are included, so a value may have no effect.
- Made for desktop boards with an AMI BIOS. Values are confirmed on one real board: MSI MAG B760M MORTAR II (MS-7E13).
  Menus are checked on BIOS images of twelve boards from ASUS, Gigabyte, ASRock and MSI, for Intel and AMD. For the other
  eleven boards, nobody has confirmed the values yet.
- On AMD boards the menu may repeat a setting for each CPU family.

## Build and test

Requires the .NET 10 SDK. Run from source with `dotnet run --project src/RigPolice.Probe.Cli --`.

```
dotnet test
```

To include real BIOS images, download them from the vendors first (about 470 MB on disk):

```
powershell -ExecutionPolicy Bypass -File tools/Get-BiosImages.ps1
```

Images and expected results are listed in `tests/RigPolice.Probe.Core.Tests/bios-images.json`.

## License

[Apache 2.0](LICENSE). See also [third-party notices](THIRD-PARTY-NOTICES.md).

---

<div align="center">

Did Probe help you find a changed setting? Consider giving it a [⭐ on GitHub](https://github.com/vadyaravadim/rigpolice-probe),
or send a board report to help verify more boards.

[Send a board report](https://github.com/vadyaravadim/rigpolice-probe/blob/main/docs/board-report.md) · [Report Issues](https://github.com/vadyaravadim/rigpolice-probe/issues) · [RigPolice](https://rigpolice.com/?utm_source=github&utm_medium=readme&utm_campaign=rigpolice-probe)

</div>
