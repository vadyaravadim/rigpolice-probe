---
paths:
  - '.github/workflows/release.yml'
  - '.github/workflows/build.yml'
  - 'tools/Publish.ps1'
  - 'tools/Test-Release.ps1'
  - 'mcpb/**'
  - 'npm/**'
---

# RigPolice Probe: release

- A `v*` tag on a commit from `main` ships the release. A tag with a hyphen, such as `v0.2.0-beta.1`, is a beta.
- Every release publishes its entry to the official MCP Registry. Only stable releases go to winget.
- Stable 0.2.0 waits until winget-pkgs accepts 0.1.0: the winget job updates a package that must already be there.
- Every release publishes the npm package `rigpolice-probe`, which holds the same exe and runs with `npx`. A stable release gets the tag
  `latest`, a beta gets `beta`. A stable release also moves `beta` to itself, unless `beta` is already
  on a newer version. The job uses npm trusted publishing from `release.yml` and the environment `npm`, so there is no token. The trusted
  publisher needs permission for `npm publish` and `npm dist-tag`.
- No NuGet package: it would need the .NET SDK, and Probe ships as one exe that needs no installation of .NET.
- The exe is not code signed. The release carries `SHA256SUMS.txt`, and the README says that Windows may show a warning.
- The README names a winget command as working only after winget-pkgs has accepted the package.
- The README links the zip and the `.mcpb` of one beta, because `releases/latest` skips betas. After every beta, once its
  release is out, move these links and the version beside them. After 0.2.0 use `releases/latest/download`.
- Until 0.2.0 the owner also runs `npm dist-tag add rigpolice-probe@<version> latest` after every beta, because the README recommends
  `@latest` and the npm page shows the README of that version.
