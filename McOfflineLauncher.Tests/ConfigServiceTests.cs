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
    public void SaveAndLoad_MovingExeToNewFolder_RemembersSettingsViaUserFallback()
    {
        string folderA = Path.Combine(_tempRoot, "FolderA");
        string folderB = Path.Combine(_tempRoot, "FolderB");
        string userAppData = Path.Combine(_tempRoot, "AppData");
        string fakeMcDir = Path.Combine(_tempRoot, "RealMc");
        Directory.CreateDirectory(folderA);
        Directory.CreateDirectory(folderB);
        Directory.CreateDirectory(fakeMcDir);

        // Save in FolderA
        var svcA = new ConfigService(folderA, userAppData);
        svcA.Save(new LauncherConfig
        {
            MinecraftDirectory = fakeMcDir,
            SelectedVersion = "1.21-fabric",
            SelectedJavaPath = @"C:\Java21\bin\java.exe",
            PlayerName = "Alex",
            MemoryMb = 4096,
            MemoryOptimization = MemoryOptimizationMode.ZgcLowLatency,
            VersionIsolation = true,
            UseJavaw = false
        });

        Assert.True(File.Exists(svcA.ConfigFilePath));
        Assert.True(File.Exists(svcA.UserConfigFilePath));

        // Simulate moving ONLY the .exe to FolderB (no local launcher_config.json in FolderB)
        var svcB = new ConfigService(folderB, userAppData);
        Assert.False(File.Exists(svcB.ConfigFilePath));

        var loaded = svcB.Load();
        Assert.Equal(fakeMcDir, loaded.MinecraftDirectory);
        Assert.Equal("1.21-fabric", loaded.SelectedVersion);
        Assert.Equal(@"C:\Java21\bin\java.exe", loaded.SelectedJavaPath);
        Assert.Equal("Alex", loaded.PlayerName);
        Assert.Equal(4096, loaded.MemoryMb);
        Assert.Equal(MemoryOptimizationMode.ZgcLowLatency, loaded.MemoryOptimization);
        Assert.True(loaded.VersionIsolation);
        Assert.False(loaded.UseJavaw);
    }

    [Fact]
    public void Load_WhenBothLocalAndUserExist_LoadsNewerOne()
    {
        string localDir = Path.Combine(_tempRoot, "LocalDir");
        string userDir = Path.Combine(_tempRoot, "UserDir");
        string fakeMcDir = Path.Combine(_tempRoot, "Mc");
        Directory.CreateDirectory(localDir);
        Directory.CreateDirectory(userDir);
        Directory.CreateDirectory(fakeMcDir);

        var svc = new ConfigService(localDir, userDir);
        svc.Save(new LauncherConfig { MinecraftDirectory = fakeMcDir, PlayerName = "OldName", MemoryMb = 2048 });

        // Make user config newer (simulating edits made after moving exe elsewhere and moving back)
        File.SetLastWriteTimeUtc(svc.ConfigFilePath, DateTime.UtcNow.AddMinutes(-10));
        File.WriteAllText(svc.UserConfigFilePath, $$"""
        {
          "MinecraftDirectory": "{{fakeMcDir.Replace("\\", "\\\\")}}",
          "PlayerName": "NewerName",
          "MemoryMb": 4096
        }
        """);
        File.SetLastWriteTimeUtc(svc.UserConfigFilePath, DateTime.UtcNow);

        var loaded = svc.Load();
        Assert.Equal("NewerName", loaded.PlayerName);
        Assert.Equal(4096, loaded.MemoryMb);
    }
}
