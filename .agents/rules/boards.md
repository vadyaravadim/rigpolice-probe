---
paths:
  - 'boards.json'
  - 'docs/board-report.md'
  - '.github/ISSUE_TEMPLATE/board-report.yml'
  - 'src/RigPolice.Probe.Core/Firmware/VerifiedBoards.cs'
  - 'src/RigPolice.Probe.Core/Sensors/KnownBoards.cs'
  - 'src/RigPolice.Probe.Cli/BoardReport.cs'
---

# RigPolice Probe: boards

- `boards.json` is the source: Probe embeds it, and the table on rigpolice.com is built from a copy. A field change breaks the site.
- Settings are `verified` only after a report from a real board where five settings, two of them not the default, matched the BIOS
  menu. Decoded menus alone are `menus`.
- One such report confirms the vendor.
- A wrong value means that the next release must stop reading BIOS settings on boards of that vendor until the cause is fixed.
- One board has one entry. Boards that nobody has checked are not listed.
- The user sends the report through the GitHub form. Probe never sends it.
- The field reference and the user guide are in `docs/board-report.md`.
