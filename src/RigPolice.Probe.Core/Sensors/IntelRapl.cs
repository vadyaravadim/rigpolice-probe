using System.Runtime.Intrinsics.X86;
using System.Runtime.Versioning;
using System.Text.Json.Serialization;
using LibreHardwareMonitor.PawnIo;

namespace RigPolice.Probe.Core.Sensors;

public sealed record IntelRapl(
    [property: JsonRequired] double Pl1Watts,
    [property: JsonRequired] double Pl2Watts,
    [property: JsonRequired] double TauSeconds,
    [property: JsonRequired] bool Pl1Enabled,
    [property: JsonRequired] bool Pl2Enabled)
{
    private const uint PowerUnitMsr = 0x606;
    private const uint PackagePowerLimitMsr = 0x610;

    [SupportedOSPlatform("windows")]
    public static IntelRapl? Read()
    {
        if (!X86Base.X64.IsSupported || !SensorReader.IsDriverInstalled)
            return null;

        var vendor = X86Base.CpuId(0, 0);
        if (vendor.Ebx != 0x756E6547 || vendor.Edx != 0x49656E69 || vendor.Ecx != 0x6C65746E ||
            !IsRaptorLake(X86Base.CpuId(1, 0).Eax))
            return null;

        var module = new IntelMsr();
        try
        {
            return module.ReadMsr(PowerUnitMsr, out var units) && module.ReadMsr(PackagePowerLimitMsr, out var limits)
                ? Decode(units, limits) : null;
        }
        finally
        {
            module.Close();
        }
    }

    internal static bool IsRaptorLake(int signature) =>
        (signature & 0x0FFF0FF0) is 0xB0670 or 0xB06A0 or 0xB06F0;

    internal static IntelRapl? Decode(ulong units, ulong limits)
    {
        if (units == 0 || limits == 0)
            return null;

        const ulong powerMask = 0x7FFF;
        const ulong enabled = 1UL << 15;
        var wattsPerUnit = 1d / (1 << (int)(units & 0xF));
        var secondsPerUnit = 1d / (1 << (int)((units >> 16) & 0xF));
        var exponent = (int)((limits >> 17) & 0x1F);
        var fraction = (limits >> 22) & 3;
        var tau = (1L << exponent) * (1 + fraction / 4d) * secondsPerUnit;
        var shortLimit = limits >> 32;

        return new IntelRapl((limits & powerMask) * wattsPerUnit, (shortLimit & powerMask) * wattsPerUnit,
            tau, (limits & enabled) != 0, (shortLimit & enabled) != 0);
    }
}
