# Privacy

RigPolice Probe runs on your PC. It has no account, telemetry, crash reports or update checks, and Probe itself opens no
network connection. We receive nothing from Probe unless you send it to us yourself.

This page covers version 0.1.0 and later. Version 0.1.0 has no `init` or `report`, does not search your Downloads folder and never
opens a browser or winget.

## What Probe reads and why

- Your motherboard model, BIOS version and BIOS settings.
- Memory modules, PCI Express devices and displays, with their names, and the part numbers of memory modules.
- Sensors and power limits of the processor, and sensors of the graphics card, memory, motherboard and drives.

Probe reads this data only when you run a command or your AI client calls a tool. It uses the data to show, save and compare your
settings, hardware and sensor readings, to find the right BIOS image and to prepare the reports you ask for.

If you ask Probe to find a downloaded BIOS image, it also opens recent zip files in your Downloads folder.

Device names are shown and saved as Windows, the device or the sensor library reports them. The hardware tables that Windows gives to
Probe can contain serial numbers. Probe does not save them or include them in its hardware lists, and it does not look up your
computer name or network addresses.

To read BIOS settings, Probe loads the UEFI variables of your PC into memory. They can contain password hashes. Probe shows and saves the
settings that it decodes from them. `rigprobe bios check` also shows the names, sizes, identifiers and attributes of variables, and a
board report includes its output. Probe never shows or saves the raw contents, and it does not decode password fields.

## What stays on your PC

Snapshots, reports and BIOS images are in `%USERPROFILE%\rigprobe`, or in the files and folders that you choose. A snapshot also has the
time when it was taken. The files are not encrypted, and Probe does not delete them. To remove the data, delete that folder and
any files you saved elsewhere.

## What can leave your PC

**An AI client.** If you add Probe to an AI client, Probe gives its answers to that client on your PC, and the client normally sends
them to its AI provider. The answers contain the data listed above. Answers and error messages can also contain full paths of files
on your PC, which usually include your Windows user name. The privacy policy of the client and its provider applies. To stop this,
remove `rigprobe` from the client.

**Reports that you share.** `rigprobe report` makes files and links, but sends nothing.

- A link from `report --link` holds the report itself, so anyone with the link can read it. Browsers do not send that part of the link to
  rigpolice.com. Opening the link is a normal visit to the site, and its [privacy policy](https://rigpolice.com/privacy/) applies.
- The link to the GitHub form, also saved in `report-form.html`, passes your board, BIOS and Probe versions and some BIOS settings to GitHub when you open it. It also
  passes the `bios check` output, unless that would make the link too long. A submitted board report is public.

**Your browser and winget.** If you agree, Probe opens a page or a file of your motherboard vendor in your browser, and the address can
contain the board model. If you agree, it also starts winget to install the PawnIO driver. The privacy policies of those sites and
services apply.

**Downloads and updates.** Downloading or updating Probe goes through GitHub, npm or winget, and their privacy policies apply. If you start
Probe with npx, npm can contact its registry at each start to look for a new version.

## Questions

[Open an issue](https://github.com/vadyaravadim/rigpolice-probe/issues). Issues are public, so do not include personal data. Changes to
this page are in its [history](https://github.com/vadyaravadim/rigpolice-probe/commits/main/PRIVACY.md).
