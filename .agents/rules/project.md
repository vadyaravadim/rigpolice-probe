---
description: 'RigPolice Probe engineering facts that hold for every edit: boundaries, how BIOS settings are read, dependencies'
---

# RigPolice Probe: engineering facts

## Boundaries

- Probe collects facts and does not judge them. It never changes the BIOS or Windows settings.
- Probe opens no network connection. The user downloads the BIOS image; Probe only opens the vendor page in a browser.
- A snapshot holds decoded settings only, never raw UEFI variables: those can contain password hashes. It has no serial numbers.
- A diff says what changed, never that a setting caused it: two snapshots do not separate an effect from noise.
- An unverified board gets a warning on screen and a flag in the snapshot, because an AI client does not see the README.
- The MCP server has the same data and the same limits as the command line.
- The README promises only what was checked, and names the checked boards.

## BIOS settings

- Values come from UEFI variables through Windows, with administrator rights. Names and offsets come from the BIOS image of the
  installed version, parsed on the user's PC. Offsets move between versions, so never keep offset tables by hand.
- An image of another BIOS version is refused, never guessed from.
- A comparison across BIOS versions is an estimate: each match states its confidence, and an uncertain match is not a change.
- BIOS images belong to the vendors. The repository holds links and hashes, and tests download their own images.

## Dependencies

- The code is Apache 2.0. A dependency needs a compatible license: permissive (MIT, BSD, Apache), or MPL 2.0 and LGPL 2.1
  for unmodified libraries. GPL code is never bundled.
- A new or updated package updates `THIRD-PARTY-NOTICES.md` in the same change.

## Pull requests

- GitHub groups release notes by label, not by title. Create the pull request with its label: `gh pr create --label <label>`.
  Use `enhancement` for a feature, `bug` for a fix and `documentation` for docs. Only internal work has no label and lands in Other.
