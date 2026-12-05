using McOfflineLauncher.Services;
using Xunit;

namespace McOfflineLauncher.Tests;

public sealed class VersionResolverTests : IDisposable
{
    private readonly string _tempMcDir;

    public VersionResolverTests()
    {
        _tempMcDir = Path.Combine(Path.GetTempPath(), $"mc_resolver_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(_tempMcDir, "versions"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempMcDir, recursive: true); } catch { }
    }

    private void WriteVersionJson(string name, string json)
    {
        string dir = Path.Combine(_tempMcDir, "versions", name);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, $"{name}.json"), json);
    }

    [Fact]
    public void Resolve_InheritsFrom_MergesFieldsAppendsArgumentsAndInheritsJavaVersion()
    {
        WriteVersionJson("1.20.4", """
        {
          "id": "1.20.4",
          "type": "release",
          "mainClass": "net.minecraft.client.main.Main",
          "assets": "12",
          "javaVersion": { "majorVersion": 17 },
          "arguments": {
            "jvm": ["-DparentJvm=1", "-cp", "${classpath}"],
            "game": ["--username", "${auth_player_name}"]
          },
          "libraries": [
            { "name": "com.example:lib:1.0" }
          ]
        }
        """);

        WriteVersionJson("1.20.4-fabric", """
        {
          "id": "1.20.4-fabric",
          "inheritsFrom": "1.20.4",
          "mainClass": "net.fabricmc.loader.impl.launch.knot.KnotClient",
          "arguments": {
            "jvm": ["-DFabricMcEmu=net.minecraft.client.main.Main"],
            "game": ["--fabricArg", "yes"]
          },
          "libraries": [
            { "name": "com.example:lib:2.0" }
          ]
        }
        """);

        var resolver = new VersionResolver();
        var resolved = resolver.Resolve(_tempMcDir, "1.20.4-fabric");

        Assert.Equal("net.fabricmc.loader.impl.launch.knot.KnotClient", resolved.MainClass);
        Assert.Equal(17, resolved.RequiredJavaMajor);
        Assert.False(resolved.IsJavaMajorDefaulted);
        Assert.Equal(["1.20.4-fabric", "1.20.4"], resolved.InheritanceChain);

        // Child arguments appended after parent
        var jvmStrings = resolved.JvmArguments.Select(e => e.GetString()).ToList();
        Assert.Equal(["-DparentJvm=1", "-cp", "${classpath}", "-DFabricMcEmu=net.minecraft.client.main.Main"], jvmStrings);

        var gameStrings = resolved.GameArguments.Select(e => e.GetString()).ToList();
        Assert.Equal(["--username", "${auth_player_name}", "--fabricArg", "yes"], gameStrings);

        // Libraries accumulated parent then child
        Assert.Equal(2, resolved.Libraries.Count);
        Assert.Equal("com.example:lib:1.0", resolved.Libraries[0].Name);
        Assert.Equal("com.example:lib:2.0", resolved.Libraries[1].Name);
    }

    [Fact]
    public void Resolve_LegacyMinecraftArguments_ChildOverridesParent_AndDefaultsJava8()
    {
        WriteVersionJson("1.12.2", """
        {
          "id": "1.12.2",
          "mainClass": "net.minecraft.client.main.Main",
          "minecraftArguments": "--username ${auth_player_name} --version ${version_name}"
        }
        """);

        WriteVersionJson("1.12.2-forge", """
        {
          "id": "1.12.2-forge",
          "inheritsFrom": "1.12.2",
          "mainClass": "net.minecraft.launchwrapper.Launch",
          "minecraftArguments": "--username ${auth_player_name} --tweakClass net.minecraftforge.fml.common.launcher.FMLTweaker"
        }
        """);

        var resolver = new VersionResolver();
        var resolved = resolver.Resolve(_tempMcDir, "1.12.2-forge");

        Assert.Equal(8, resolved.RequiredJavaMajor);
        Assert.True(resolved.IsJavaMajorDefaulted);
        Assert.Contains("--tweakClass", resolved.MinecraftArguments);
        Assert.DoesNotContain("--version", resolved.MinecraftArguments);
    }

    [Fact]
    public void Resolve_Cycle_ThrowsVersionResolutionException()
    {
        WriteVersionJson("A", """{ "id": "A", "inheritsFrom": "B", "mainClass": "Main" }""");
        WriteVersionJson("B", """{ "id": "B", "inheritsFrom": "A", "mainClass": "Main" }""");

        var resolver = new VersionResolver();
        var ex = Assert.Throws<VersionResolutionException>(() => resolver.Resolve(_tempMcDir, "A"));
        Assert.Contains("循环", ex.Message);
    }

    [Fact]
    public void Resolve_MissingParent_ThrowsVersionResolutionException()
    {
        WriteVersionJson("child", """{ "id": "child", "inheritsFrom": "nonexistent-parent", "mainClass": "Main" }""");

        var resolver = new VersionResolver();
        var ex = Assert.Throws<VersionResolutionException>(() => resolver.Resolve(_tempMcDir, "child"));
        Assert.Contains("nonexistent-parent", ex.Message);
    }
}
