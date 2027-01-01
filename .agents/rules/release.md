---
paths:
  - 'claude-plugin/**'
  - '.github/workflows/release.yml'
  - '.github/workflows/build.yml'
  - 'tools/Publish.ps1'
  - 'tools/Test-Release.ps1'
  - 'tools/Test-WithoutDriver.ps1'
  - 'mcpb/**'
  - 'npm/**'
---

# RigPolice Probe: release

- A `v*` tag on a commit from `main` ships the release. A tag with a hyphen, such as `v0.2.0-beta.1`, is a beta.
- Every release publishes its entry to the official MCP Registry. Only stable releases go to winget.
- The winget job runs `wingetcreate update`, so it needs the package in winget-pkgs. Until the first pull request is accepted, the
  job fails and that pull request is updated by hand.
- Every release publishes the npm package `rigpolice-probe`, which holds the same exe and runs with `npx`. A stable release gets the tag
  `latest`, a beta gets `beta`. A stable release also moves `beta` to itself, unless `beta` is already
  on a newer version. The job uses npm trusted publishing from `release.yml` and the environment `npm`, so there is no token. The trusted
  publisher needs permission for `npm publish` and `npm dist-tag`.
- Anthropic's plugin directory follows `main` and runs the npm package pinned in `claude-plugin/.mcp.json`, so the release commit sets the version in
  `claude-plugin/.claude-plugin/plugin.json` and that pin to the released version. `Test-Release.ps1` checks both and the icon against `mcpb/icon.png`; a CI build with the placeholder version `0.0.0-ci` checks only that the pin names the plugin's version.
- No NuGet package: it would need the .NET SDK, and Probe ships as one exe that needs no installation of .NET.
- The exe is not code signed. The release carries `SHA256SUMS.txt`, and the README says that Windows may show a warning.
- The README names a winget command as working only after winget-pkgs has accepted the package.
- The README links the zip and the `.mcpb` as `releases/latest/download/<file>`, which skips betas, so a release needs no link change.
