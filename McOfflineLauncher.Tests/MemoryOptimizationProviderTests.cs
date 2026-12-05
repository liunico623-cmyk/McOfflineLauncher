using McOfflineLauncher.Models;
using McOfflineLauncher.Services;
using Xunit;

namespace McOfflineLauncher.Tests;

public sealed class MemoryOptimizationProviderTests
{
    [Fact]
    public void Off_ReturnsNoExtraArgs()
    {
        var result = MemoryOptimizationProvider.Build(MemoryOptimizationMode.Off, 2048, 21);
        Assert.Empty(result.Arguments);
        Assert.Null(result.Warning);
    }

    [Fact]
    public void Auto_UsesG1ForJava8And17_UsesGenZgcForJava21_UsesCompactHeadersZgcForJava25()
    {
        var j8 = MemoryOptimizationProvider.Build(MemoryOptimizationMode.Auto, 2048, 8);
        Assert.Contains("-Xms1024M", j8.Arguments);
        Assert.Contains("-XX:+UseG1GC", j8.Arguments);
        Assert.DoesNotContain("-XX:+UseZGC", j8.Arguments);

        var j17 = MemoryOptimizationProvider.Build(MemoryOptimizationMode.Auto, 4096, 17);
        Assert.Contains("-Xms2048M", j17.Arguments);
        Assert.Contains("-XX:+UseG1GC", j17.Arguments);

        var j21 = MemoryOptimizationProvider.Build(MemoryOptimizationMode.Auto, 4096, 21);
        Assert.Contains("-Xms2048M", j21.Arguments);
        Assert.Contains("-XX:+UseZGC", j21.Arguments);
        Assert.Contains("-XX:+ZGenerational", j21.Arguments);
        Assert.Contains("-XX:+UseStringDeduplication", j21.Arguments);
        Assert.DoesNotContain("-XX:+UseCompactObjectHeaders", j21.Arguments);

        var j25 = MemoryOptimizationProvider.Build(MemoryOptimizationMode.Auto, 4096, 25);
        Assert.Contains("-Xms2048M", j25.Arguments);
        Assert.Contains("-XX:+UseZGC", j25.Arguments);
        Assert.Contains("-XX:+UseCompactObjectHeaders", j25.Arguments);
        Assert.Contains("-XX:+UseStringDeduplication", j25.Arguments);
        Assert.DoesNotContain("-XX:+ZGenerational", j25.Arguments);
    }

    [Fact]
    public void ZgcLowLatency_OnJava8_SafelyFallsBackToG1WithWarning()
    {
        var result = MemoryOptimizationProvider.Build(MemoryOptimizationMode.ZgcLowLatency, 2048, 8);
        Assert.Contains("-XX:+UseG1GC", result.Arguments);
        Assert.DoesNotContain("-XX:+UseZGC", result.Arguments);
        Assert.NotNull(result.Warning);
        Assert.Contains("回退", result.Warning);
    }
}
