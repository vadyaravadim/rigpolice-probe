---
paths:
  - 'src/RigPolice.Probe.Cli/ReportLink.cs'
  - 'src/RigPolice.Probe.Cli/HtmlReport.cs'
  - 'src/RigPolice.Probe.Cli/ReportContent.cs'
  - 'src/RigPolice.Probe.Cli/Commands.cs'
  - 'src/RigPolice.Probe.Cli/Arguments.cs'
  - 'src/RigPolice.Probe.Core/Snapshots/MainSensors.cs'
  - 'tests/RigPolice.Probe.Core.Tests/ReportLinkTests.cs'
---

# RigPolice Probe: what rigpolice.com depends on

- `report --link` is a contract with the page `/system/bios-report/`: the site keeps the same example in its tests. A red
  `Holds_the_format_that_the_site_reads` means changing the site too, not only the example.
- The site ships first, then the Probe release that writes the new links.
- An incompatible change takes a new number after `#`, and posted links must keep opening. The page ignores a new top-level field, but
  refuses a reading or a setting with another number of elements.
- The page refuses a report over its own limits, which equal the `Max` limits in `ReportLink.cs`: raise them on the page first. Only
  `MaxLength` is lower than the page allows.
- The page groups readings by name: `GPU ` is graphics, `Vcore` and `VRM` are the motherboard, the rest is the CPU. A new name in
  `MainSensors.cs` needs a check there.
- A shared report never counts as a board report: anyone can edit a link.
- `/system/bios-settings-reader/` and `/system/bios-report/` quote commands and link to the README section
  `Use with an AI client` and to `docs/board-report.md`. Renaming any of these needs a change on the site.
