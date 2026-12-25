namespace RigPolice.Probe.Core.Firmware;

/// <summary>Finds the variables that usually hold BIOS menu settings.</summary>
public static class SetupVariables
{
    /// <summary>Main settings variable on AMI Aptio firmware.</summary>
    public const string Main = "Setup";

    public static bool IsMain(UefiVariable variable) =>
        variable.Name == Main && !variable.Data.IsEmpty;

    /// <summary>
    /// Matches by name, for example Setup, CpuSetup or SaSetup. This is a hint:
    /// only the form data in the BIOS image says which variable holds which setting.
    /// </summary>
    public static bool IsCandidate(UefiVariable variable) =>
        !variable.Data.IsEmpty && variable.Name.Contains("Setup", StringComparison.OrdinalIgnoreCase)
        && variable.Name != "SetupMode"; // Secure Boot state, not a menu setting.
}
