using McOfflineLauncher.Models;
using McOfflineLauncher.Services;
using Xunit;

namespace McOfflineLauncher.Tests;

public sealed class ConfigServiceTests : IDisposable
{
    private readonly string _tempRoot;

    public ConfigServiceTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"mc_cfg_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempRoot, recursive: true); } catch { }
    }

    [Fact]
    public void SaveAndLoad_PersistsStrictlyToExternalConfigFile()
    {
        string exeDir = Path.Combine(_tempRoot, "LauncherDir");
        string fakeMcDir = Path.Combine(_tempRoot, "RealMc");
        Directory.CreateDirectory(exeDir);
        Directory.CreateDirectory(fakeMcDir);

        var svc = new ConfigService(exeDir);
        svc.Save(new LauncherConfig
        {
            MinecraftDirectory = fakeMcDir,
            SelectedVersion = "1.21-fabric",
            SelectedJavaPath = @"C:\Java21\bin\java.exe",
            AutoSelectJava = false,
            PlayerName = "Alex",
            RecentPlayerNames = ["Alex", "Steve"],
            MemoryMb = 4096,
            MemoryOptimization = MemoryOptimizationMode.ZgcLowLatency,
            CustomJvmArguments = "-XX:+AlwaysPreTouch",
            UseCustomResolution = true,
            WindowWidth = 1600,
            WindowHeight = 900,
            MinimizeOnLaunch = true,
            VersionIsolation = true,
            UseJavaw = false
        });

        Assert.True(File.Exists(svc.ConfigFilePath));

        var loaded = svc.Load();
        Assert.Equal(fakeMcDir, loaded.MinecraftDirectory);
        Assert.Equal("1.21-fabric", loaded.SelectedVersion);
        Assert.Equal(@"C:\Java21\bin\java.exe", loaded.SelectedJavaPath);
        Assert.False(loaded.AutoSelectJava);
        Assert.Equal("Alex", loaded.PlayerName);
        Assert.Equal(["Alex", "Steve"], loaded.RecentPlayerNames);
        Assert.Equal(4096, loaded.MemoryMb);
        Assert.Equal(MemoryOptimizationMode.ZgcLowLatency, loaded.MemoryOptimization);
        Assert.Equal("-XX:+AlwaysPreTouch", loaded.CustomJvmArguments);
        Assert.True(loaded.UseCustomResolution);
        Assert.Equal(1600, loaded.WindowWidth);
        Assert.Equal(900, loaded.WindowHeight);
        Assert.True(loaded.MinimizeOnLaunch);
        Assert.True(loaded.VersionIsolation);
        Assert.False(loaded.UseJavaw);
    }

    [Fact]
    public void Load_WithoutLocalConfigFile_ReturnsCleanDefaults()
    {
        string emptyDir = Path.Combine(_tempRoot, "EmptyDir");
        Directory.CreateDirectory(emptyDir);

        var svc = new ConfigService(emptyDir);
        Assert.False(File.Exists(svc.ConfigFilePath));

        var loaded = svc.Load();
        Assert.Equal("Player", loaded.PlayerName);
        Assert.Equal(2048, loaded.MemoryMb);
        Assert.Equal(1280, loaded.WindowWidth);
        Assert.Equal(720, loaded.WindowHeight);
        Assert.True(loaded.AutoSelectJava);
    }
}
