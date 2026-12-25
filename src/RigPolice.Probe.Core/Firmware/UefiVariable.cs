namespace RigPolice.Probe.Core.Firmware;

[Flags]
public enum UefiVariableAttributes : uint
{
    None = 0,
    NonVolatile = 0x01,
    BootServiceAccess = 0x02,
    RuntimeAccess = 0x04,
}

/// <summary>
/// A UEFI variable. <see cref="Data"/> may hold secrets such as password hashes, so never print it.
/// </summary>
public sealed record UefiVariable(
    string Name,
    Guid VendorGuid,
    UefiVariableAttributes Attributes,
    ReadOnlyMemory<byte> Data);
