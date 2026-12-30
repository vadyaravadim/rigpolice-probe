---
paths:
  - 'src/RigPolice.Probe.Core/Sensors/**'
  - 'src/RigPolice.Probe.Core/Snapshots/MainSensors.cs'
  - 'src/RigPolice.Probe.Core/*.csproj'
  - 'src/RigPolice.Probe.Cli/DriverSetup.cs'
  - 'src/RigPolice.Probe.Cli/SensorCommands.cs'
  - 'src/RigPolice.Probe.Cli/SensorProbe.cs'
---

# RigPolice Probe: sensors and the driver

- **One kernel driver: PawnIO.** It is GPL and is not bundled. `rigprobe init` and `rigprobe snapshot` start winget to install it only after
  the user agrees.
- BIOS settings, memory, PCI Express and displays must keep working without the driver.
- **A LibreHardwareMonitor update must select PawnIO in code.** 0.9.6 contains no driver. In the 0.9.7 previews the default is
  HAWK, a second driver that the library unpacks and starts by itself. Set `HardwareDriver.Kind = HardwareDriverKind.PawnIo` before
  `Computer.Open()`. Fixing only the renamed namespaces would start HAWK on user PCs.
- LibreHardwareMonitor types stay inside `SensorReader.cs` and `IntelRapl.cs`; the rest of the code uses `SensorSummary`.
- `SensorReader.IsDriverInstalled` reads the registry itself: the library checks for PawnIO once per process and would miss a driver
  that `rigprobe` has just installed. After an update, compare it with the library's `PawnIo` class.
- `MainSensors.cs` depends on the library's sensor names and `KnownBoards.cs` on its identifiers. Check both after an update.
