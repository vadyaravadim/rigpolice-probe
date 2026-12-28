using System.Text.Json.Serialization;

namespace RigPolice.Probe.Core.Sensors;

public sealed record SensorTiming([property: JsonRequired] double ElapsedSeconds, [property: JsonRequired] int Samples);
