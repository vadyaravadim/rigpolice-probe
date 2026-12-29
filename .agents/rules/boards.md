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
- One setting with a photo of the BIOS menu is enough to report a wrong value.
- A reported wrong value does not stop reading on any board. First rule out a different menu entry with the same name, raw units,
  a measured value next to `Auto`, and an image of another version. A confirmed one sets the board to `wrong`.
- The fix ships in a beta with a test on that image. In the same issue, give the reporter the direct link to the zip of that beta,
  because `releases/latest` skips betas, and one ready command: `bios read --find` with the setting and, if they used it,
  `--allow-unknown-version`. It finds the image in the default folder by itself. Compare its output with their photo, so they do not restart again. The issue stays open and the board stays
  `wrong` until the values match. Then it is `menus`, or `verified` after five matches.
- One board has one entry. Boards that nobody has checked are not listed.
- The user sends the report through the GitHub form. Probe never sends it.
- The field reference and the user guide are in `docs/board-report.md`.
