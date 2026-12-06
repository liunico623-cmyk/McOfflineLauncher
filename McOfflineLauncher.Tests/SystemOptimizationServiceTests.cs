using McOfflineLauncher.Services;
using Microsoft.Win32;
using Xunit;

namespace McOfflineLauncher.Tests;

public sealed class SystemOptimizationServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _testSubKey;

    public SystemOptimizationServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"mc_sysopt_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _testSubKey = $@"Software\McOfflineLauncher_UnitTest_{Guid.NewGuid():N}";
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
        try { Registry.CurrentUser.DeleteSubKeyTree(_testSubKey, throwOnMissingSubKey: false); } catch { }
    }

    [Fact]
    public void ApplyHighPerformanceGpuPreference_WritesGpuPreference2ForJavaAndSiblingJavaw()
    {
        string javaPath = Path.Combine(_tempDir, "java.exe");
        string javawPath = Path.Combine(_tempDir, "javaw.exe");
        File.WriteAllText(javaPath, "stub");
        File.WriteAllText(javawPath, "stub");

        var (success, configured, error) = SystemOptimizationService.ApplyHighPerformanceGpuPreference(
            javaPath,
            registrySubKeyOverride: _testSubKey);

        Assert.True(success, error);
        Assert.Equal(2, configured.Count);

        using var key = Registry.CurrentUser.OpenSubKey(_testSubKey);
        Assert.NotNull(key);
        Assert.Equal("GpuPreference=2;", key!.GetValue(Path.GetFullPath(javaPath)) as string);
        Assert.Equal("GpuPreference=2;", key.GetValue(Path.GetFullPath(javawPath)) as string);
    }

    [Fact]
    public void TrimMemoryBeforeLaunch_ExecutesSafelyAndReturnsValidReport()
    {
        var report = SystemOptimizationService.TrimMemoryBeforeLaunch();

        Assert.True(report.BeforeAvailableMb > 0);
        Assert.True(report.AfterAvailableMb > 0);
        Assert.True(report.TrimmedProcessCount >= 1);
    }
}
