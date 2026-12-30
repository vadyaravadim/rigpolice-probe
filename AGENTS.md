# RigPolice Probe

A free command line tool for Windows that reads BIOS settings, sensors and PC facts, saves them to a snapshot and compares two
snapshots. `rigprobe mcp` gives AI clients the same data.

- Probe is read-only. Do not add network connections, BIOS writes or process spawning to Core.
- Never commit firmware images, PC snapshots, secrets, dumps or keys.
- Once per clone, run `git config core.hooksPath .githooks`.
- Before delivery run `dotnet restore --locked-mode -warnaserror`, `dotnet build -c Release --no-restore -warnaserror`, `dotnet test -c Release --no-build`,
  `dotnet format whitespace RigPolice.Probe.slnx --verify-no-changes`, `tools/Test-Inspections.ps1`.

## Rules

Read `.agents/rules/project.md` before any change. Read the others before you touch their files, if they are not already loaded:

- `.agents/rules/sensors.md`: sensors, the kernel driver, a LibreHardwareMonitor update.
- `.agents/rules/boards.md`: `boards.json`, board reports, what counts as verified.
- `.agents/rules/release.md`: tags, signing, winget, the MCP Registry.
- `.agents/rules/site.md`: report links, commands and sensor names that rigpolice.com depends on.

This repository is public: plans, keyword research and outreach do not belong here.
