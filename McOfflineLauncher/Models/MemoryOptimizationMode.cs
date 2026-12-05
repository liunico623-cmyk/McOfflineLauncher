using System.Text.Json.Serialization;

namespace McOfflineLauncher.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MemoryOptimizationMode
{
    Off = 0,
    Auto = 1,
    G1Gc = 2,
    ZgcLowLatency = 3
}

public sealed record MemoryOptimizationOption(MemoryOptimizationMode Mode, string DisplayName);
