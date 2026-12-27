# RigPolice Probe

- Probe is read-only. Do not add network connections, BIOS writes or process spawning to Core.
- Never commit firmware images, PC snapshots, secrets, dumps or keys.
- Once per clone, run `pwsh -NoProfile -File tools/Install-DevGates.ps1`.
- Before delivery run `dotnet restore --locked-mode -warnaserror`, `dotnet build -c Release --no-restore -warnaserror`, `dotnet test -c Release --no-build`.
