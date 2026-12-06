using McOfflineLauncher.Models;
using McOfflineLauncher.Services;
using Xunit;

namespace McOfflineLauncher.Tests;

public sealed class LaunchArgumentBuilderTests : IDisposable
{
    private readonly string _tempMcDir;
    private static readonly OsContext Win10X64 = new("windows", "x64", "10.0.26100");

    public LaunchArgumentBuilderTests()
    {
        _tempMcDir = Path.Combine(Path.GetTempPath(), $"mc_launch_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(_tempMcDir, "versions"));
        Directory.CreateDirectory(Path.Combine(_tempMcDir, "libraries"));
        Directory.CreateDirectory(Path.Combine(_tempMcDir, "assets", "indexes"));
        Directory.CreateDirectory(Path.Combine(_tempMcDir, "assets", "objects"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempMcDir, recursive: true); } catch { }
    }

    private void CreateFile(string relativePath, string content = "stub")
    {
        string full = Path.Combine(_tempMcDir, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    [Fact]
    public void Build_ModernFabricWithInheritance_DeduplicatesLibsKeepsNativesAndSubstitutesAllPlaceholders()
    {
        // Parent 1.21 jar (child has no jar -> inherits parent jar!)
        CreateFile(@"versions\1.21\1.21.jar");
        CreateFile(@"assets\indexes\17.json", """{"objects":{}}""");

        // Libraries
        CreateFile(@"libraries\com\google\guava\guava\21.0\guava-21.0.jar");
        CreateFile(@"libraries\com\google\guava\guava\32.1\guava-32.1.jar");
        CreateFile(@"libraries\org\lwjgl\lwjgl\3.3.3\lwjgl-3.3.3.jar");
        CreateFile(@"libraries\org\lwjgl\lwjgl\3.3.3\lwjgl-3.3.3-natives-windows.jar");
        CreateFile(@"libraries\org\lwjgl\lwjgl\3.3.3\lwjgl-3.3.3-natives-windows-arm64.jar");
        CreateFile(@"libraries\org\lwjgl\lwjgl\3.3.3\lwjgl-3.3.3-natives-windows-x86.jar");
        CreateFile(@"libraries\net\legacy\native\1.0\native-1.0.jar");
        CreateFile(@"libraries\net\legacy\native\1.0\native-1.0-natives-windows-64.jar");
        CreateFile(@"libraries\net\legacy\native\2.0\native-2.0.jar");

        // Parent JSON
        CreateFile(@"versions\1.21\1.21.json", """
        {
          "id": "1.21",
          "type": "release",
          "mainClass": "net.minecraft.client.main.Main",
          "assetIndex": { "id": "17" },
          "javaVersion": { "majorVersion": 21 },
          "arguments": {
            "jvm": [
              "-Djava.library.path=${natives_directory}",
              "-Dminecraft.launcher.brand=${launcher_name}",
              "-Dminecraft.launcher.version=${launcher_version}",
              "-DlibraryDir=${library_directory}",
              "-Dsep=${classpath_separator}",
              "-cp",
              "${classpath}"
            ],
            "game": [
              "--username", "${auth_player_name}",
              "--uuid", "${auth_uuid}",
              "--accessToken", "${auth_access_token}",
              "--session", "${auth_session}",
              "--xuid", "${auth_xuid}",
              "--clientId", "${clientid}",
              "--userType", "${user_type}",
              "--userProperties", "${user_properties}",
              "--version", "${version_name}",
              "--versionType", "${version_type}",
              "--gameDir", "${game_directory}",
              "--assetsDir", "${assets_root}",
              "--gameAssets", "${game_assets}",
              "--assetIndex", "${assets_index_name}",
              {
                "rules": [{ "action": "allow", "features": { "is_demo_user": true } }],
                "value": "--demo"
              }
            ]
          },
          "libraries": [
            { "name": "com.google.guava:guava:21.0" },
            {
              "name": "org.lwjgl:lwjgl:3.3.3",
              "downloads": { "artifact": { "path": "org/lwjgl/lwjgl/3.3.3/lwjgl-3.3.3.jar" } }
            },
            {
              "name": "org.lwjgl:lwjgl:3.3.3:natives-windows",
              "downloads": { "artifact": { "path": "org/lwjgl/lwjgl/3.3.3/lwjgl-3.3.3-natives-windows.jar" } }
            },
            {
              "name": "org.lwjgl:lwjgl:3.3.3:natives-windows-arm64",
              "downloads": { "artifact": { "path": "org/lwjgl/lwjgl/3.3.3/lwjgl-3.3.3-natives-windows-arm64.jar" } }
            },
            {
              "name": "org.lwjgl:lwjgl:3.3.3:natives-windows-x86",
              "downloads": { "artifact": { "path": "org/lwjgl/lwjgl/3.3.3/lwjgl-3.3.3-natives-windows-x86.jar" } }
            },
            {
              "name": "net.legacy:native:1.0",
              "downloads": {
                "artifact": { "path": "net/legacy/native/1.0/native-1.0.jar" },
                "classifiers": {
                  "natives-windows-64": { "path": "net/legacy/native/1.0/native-1.0-natives-windows-64.jar" }
                }
              },
              "natives": { "windows": "natives-windows-${arch}" }
            }
          ]
        }
        """);

        // Child Fabric JSON (no downloads.artifact.path -> Maven derivation; overrides guava & net.legacy:native artifact)
        CreateFile(@"versions\1.21-fabric\1.21-fabric.json", """
        {
          "id": "1.21-fabric",
          "inheritsFrom": "1.21",
          "mainClass": "net.fabricmc.loader.impl.launch.knot.KnotClient",
          "libraries": [
            { "name": "com.google.guava:guava:32.1" },
            { "name": "net.legacy:native:2.0" }
          ]
        }
        """);

        var builder = new LaunchArgumentBuilder();
        var plan = builder.Build(new LaunchRequest
        {
            MinecraftDirectory = _tempMcDir,
            VersionName = "1.21-fabric",
            PlayerName = "Notch",
            MemoryMb = 4096,
            VersionIsolation = true,
            UseJavaw = false,
            Java = new JavaInfo { JavaExePath = @"C:\Java\bin\java.exe", MajorVersion = 21, Is64Bit = true }
        }, Win10X64);

        Assert.Empty(plan.MissingFiles);
        Assert.Equal("net.fabricmc.loader.impl.launch.knot.KnotClient", plan.MainClass);
        Assert.Equal(Path.Combine(_tempMcDir, "versions", "1.21-fabric"), plan.GameDirectory);
        Assert.Equal(plan.GameDirectory, plan.WorkingDirectory);

        // Encoding & memory flags (Java 21 >= 18 includes stdout/stderr encoding)
        Assert.Contains("-Xmx4096M", plan.Arguments);
        Assert.Contains("-Dfile.encoding=UTF-8", plan.Arguments);
        Assert.Contains("-Dstdout.encoding=UTF-8", plan.Arguments);
        Assert.Contains("-Dstderr.encoding=UTF-8", plan.Arguments);

        // Dedup: child guava 32.1 wins over 21.0
        Assert.Contains(plan.ClasspathEntries, p => p.EndsWith("guava-32.1.jar", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(plan.ClasspathEntries, p => p.EndsWith("guava-21.0.jar", StringComparison.OrdinalIgnoreCase));

        // Standalone natives-windows MUST remain in classpath AND in NativeJars
        Assert.Contains(plan.ClasspathEntries, p => p.EndsWith("lwjgl-3.3.3-natives-windows.jar", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(plan.NativeJars, n => n.JarPath.EndsWith("lwjgl-3.3.3-natives-windows.jar", StringComparison.OrdinalIgnoreCase));

        // arm64 and x86 excluded
        Assert.DoesNotContain(plan.ClasspathEntries, p => p.Contains("arm64", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(plan.ClasspathEntries, p => p.Contains("natives-windows-x86", StringComparison.OrdinalIgnoreCase));

        // Legacy natives entry NOT dropped when child overrode net.legacy:native Java artifact
        Assert.Contains(plan.ClasspathEntries, p => p.EndsWith("native-2.0.jar", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(plan.NativeJars, n => n.JarPath.EndsWith("native-1.0-natives-windows-64.jar", StringComparison.OrdinalIgnoreCase));

        // Parent main jar inherited
        Assert.EndsWith("1.21.jar", plan.MainJarPath, StringComparison.OrdinalIgnoreCase);

        // Features-gated --demo omitted
        Assert.DoesNotContain("--demo", plan.Arguments);

        // Verify placeholders substituted (no ${...} remains)
        Assert.DoesNotContain(plan.Arguments, a => a.Contains("${"));
        Assert.Contains("b50ad385829d3141a2167e7d7539ba7f", plan.Arguments);
        Assert.Contains("legacy", plan.Arguments);
        Assert.Contains("{}", plan.Arguments);
    }

    [Fact]
    public void Build_LegacyVersion_InjectsCpLibraryPathMemoryUtf8_AndMaterializesVirtualAssets()
    {
        CreateFile(@"versions\1.7.10\1.7.10.jar");
        CreateFile(@"libraries\com\mojang\authlib\1.5.16\authlib-1.5.16.jar");
        CreateFile(@"assets\objects\ab\abcdef1234", "sound-data");
        CreateFile(@"assets\indexes\1.7.10.json", """
        {
          "virtual": true,
          "objects": {
            "sounds/test.ogg": { "hash": "abcdef1234", "size": 10 }
          }
        }
        """);

        CreateFile(@"versions\1.7.10\1.7.10.json", """
        {
          "id": "1.7.10",
          "type": "release",
          "mainClass": "net.minecraft.client.main.Main",
          "assets": "1.7.10",
          "minecraftArguments": "--username ${auth_player_name} --gameDir ${game_directory} --assetsDir ${game_assets}",
          "libraries": [
            { "name": "com.mojang:authlib:1.5.16" }
          ]
        }
        """);

        var builder = new LaunchArgumentBuilder();
        var plan = builder.Build(new LaunchRequest
        {
            MinecraftDirectory = _tempMcDir,
            VersionName = "1.7.10",
            PlayerName = "Steve",
            MemoryMb = 2048,
            VersionIsolation = false,
            Java = new JavaInfo { JavaExePath = @"C:\Java8\bin\java.exe", MajorVersion = 8, Is64Bit = true }
        }, Win10X64);

        Assert.Empty(plan.MissingFiles);
        Assert.Contains("-Xmx2048M", plan.Arguments);
        Assert.Contains("-Dfile.encoding=UTF-8", plan.Arguments);
        // Java 8 (< 18) should NOT receive stdout/stderr encoding flags
        Assert.DoesNotContain("-Dstdout.encoding=UTF-8", plan.Arguments);
        Assert.DoesNotContain("-Dstderr.encoding=UTF-8", plan.Arguments);
        Assert.Contains(plan.Arguments, a => a.StartsWith("-Djava.library.path="));
        Assert.Contains("-cp", plan.Arguments);

        string virtualFile = Path.Combine(_tempMcDir, "assets", "virtual", "1.7.10", "sounds", "test.ogg");
        Assert.True(File.Exists(virtualFile));
        Assert.Equal("sound-data", File.ReadAllText(virtualFile));
    }

    [Fact]
    public void Build_MissingFiles_ReportsAllMissingLibsJarAndAssetIndex()
    {
        CreateFile(@"versions\broken\broken.json", """
        {
          "id": "broken",
          "mainClass": "net.minecraft.client.main.Main",
          "assets": "missing-idx",
          "minecraftArguments": "--username ${auth_player_name}",
          "libraries": [
            { "name": "com.missing:dep:1.0" }
          ]
        }
        """);

        var builder = new LaunchArgumentBuilder();
        var plan = builder.Build(new LaunchRequest
        {
            MinecraftDirectory = _tempMcDir,
            VersionName = "broken",
            PlayerName = "Steve",
            Java = new JavaInfo { JavaExePath = @"C:\Java8\bin\java.exe", MajorVersion = 8, Is64Bit = true }
        }, Win10X64);

        Assert.Equal(3, plan.MissingFiles.Count);
        Assert.Contains(plan.MissingFiles, f => f.EndsWith("dep-1.0.jar", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(plan.MissingFiles, f => f.EndsWith("broken.jar", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(plan.MissingFiles, f => f.EndsWith("missing-idx.json", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Build_CustomJvmArgsAndCustomResolution_AreInjectedSafely()
    {
        CreateFile(@"versions\1.20\1.20.jar");
        CreateFile(@"assets\indexes\5.json", """{"objects":{}}""");
        CreateFile(@"versions\1.20\1.20.json", """
        {
          "id": "1.20",
          "type": "release",
          "mainClass": "net.minecraft.client.main.Main",
          "assets": "5",
          "arguments": {
            "jvm": ["-cp", "${classpath}"],
            "game": ["--username", "${auth_player_name}"]
          },
          "libraries": []
        }
        """);

        var builder = new LaunchArgumentBuilder();
        var plan = builder.Build(new LaunchRequest
        {
            MinecraftDirectory = _tempMcDir,
            VersionName = "1.20",
            PlayerName = "Steve",
            MemoryMb = 2048,
            CustomJvmArguments = """-XX:+AlwaysPreTouch -Dcustom.title="My Craft Window" '-Dsingle=ok'""",
            UseCustomResolution = true,
            WindowWidth = 1600,
            WindowHeight = 900,
            Java = new JavaInfo { JavaExePath = @"C:\Java21\bin\java.exe", MajorVersion = 21, Is64Bit = true }
        }, Win10X64);

        Assert.Empty(plan.MissingFiles);
        Assert.Contains("-XX:+AlwaysPreTouch", plan.Arguments);
        Assert.Contains("-Dcustom.title=My Craft Window", plan.Arguments);
        Assert.Contains("-Dsingle=ok", plan.Arguments);

        int widthIdx = plan.Arguments.IndexOf("--width");
        int heightIdx = plan.Arguments.IndexOf("--height");
        Assert.True(widthIdx >= 0 && plan.Arguments[widthIdx + 1] == "1600");
        Assert.True(heightIdx >= 0 && plan.Arguments[heightIdx + 1] == "900");
    }
}
