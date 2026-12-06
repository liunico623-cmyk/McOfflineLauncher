using System.IO.Compression;
using McOfflineLauncher.Models;
using McOfflineLauncher.Services;
using Xunit;

namespace McOfflineLauncher.Tests;

public sealed class ContentManagerServiceTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly ContentManagerService _service = new();

    public ContentManagerServiceTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"mc_content_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempRoot, recursive: true); } catch { }
    }

    [Fact]
    public void GetCategoryDirectory_RespectsVersionIsolation()
    {
        string shared = ContentManagerService.GetCategoryDirectory(_tempRoot, "1.21-fabric", false, ContentCategory.Mods);
        string isolated = ContentManagerService.GetCategoryDirectory(_tempRoot, "1.21-fabric", true, ContentCategory.Mods);

        Assert.Equal(Path.Combine(_tempRoot, "mods"), shared);
        Assert.Equal(Path.Combine(_tempRoot, "versions", "1.21-fabric", "mods"), isolated);
    }

    [Fact]
    public void Scan_ReadsFabricAndForgeMetadata_AndDistinguishesDisabledMods()
    {
        string modsDir = Path.Combine(_tempRoot, "mods");
        Directory.CreateDirectory(modsDir);

        CreateZip(Path.Combine(modsDir, "sodium-0.6.jar"), ("fabric.mod.json", """{"id":"sodium","name":"Sodium","version":"0.6.5"}"""));
        CreateZip(Path.Combine(modsDir, "jei-15.jar.disabled"), ("META-INF/mods.toml", "displayName=\"Just Enough Items\"\nversion=\"15.2.0\""));
        File.WriteAllText(Path.Combine(modsDir, "readme.txt"), "ignore me");

        var items = _service.Scan(modsDir, ContentCategory.Mods);

        Assert.Equal(2, items.Count);

        var enabledMod = items.Single(i => i.FileName == "sodium-0.6.jar");
        Assert.True(enabledMod.IsEnabled);
        Assert.Equal("Sodium", enabledMod.DisplayName);
        Assert.Equal("0.6.5", enabledMod.Version);

        var disabledMod = items.Single(i => i.FileName == "jei-15.jar.disabled");
        Assert.False(disabledMod.IsEnabled);
        Assert.Equal("Just Enough Items", disabledMod.DisplayName);
        Assert.Equal("15.2.0", disabledMod.Version);
    }

    [Fact]
    public void Scan_ResourcePacks_ReadsPackMcmetaAndStripsColorCodes_AndHandlesDirectories()
    {
        string rpDir = Path.Combine(_tempRoot, "resourcepacks");
        Directory.CreateDirectory(rpDir);

        CreateZip(Path.Combine(rpDir, "faithful.zip"), ("pack.mcmeta", """{"pack":{"description":"§aFaithful §l32x\nHD Pack"}}"""));
        string folderPack = Path.Combine(rpDir, "MyUnpackedPack");
        Directory.CreateDirectory(folderPack);
        File.WriteAllText(Path.Combine(folderPack, "pack.mcmeta"), """{"pack":{"description":{"text":"§6Custom Folder Pack"}}}""");

        var items = _service.Scan(rpDir, ContentCategory.ResourcePacks);

        Assert.Equal(2, items.Count);
        var zipPack = items.Single(i => i.FileName == "faithful.zip");
        Assert.Equal("Faithful 32x HD Pack", zipPack.Description);
        Assert.True(zipPack.CanToggle);

        var dirPack = items.Single(i => i.FileName == "MyUnpackedPack");
        Assert.True(dirPack.IsDirectory);
        Assert.False(dirPack.CanToggle);
        Assert.Equal("Custom Folder Pack", dirPack.Description);
    }

    [Fact]
    public void SetEnabled_ImportFiles_AndDelete_WorkSafely()
    {
        string shadersDir = Path.Combine(_tempRoot, "shaderpacks");
        string stagingDir = Path.Combine(_tempRoot, "staging");
        Directory.CreateDirectory(stagingDir);

        string srcZip = Path.Combine(stagingDir, "Complementary.zip");
        string wrongFile = Path.Combine(stagingDir, "not-a-shader.jar");
        CreateZip(srcZip, ("shaders/gbuffers_terrain.fsh", "// shader"));
        File.WriteAllText(wrongFile, "wrong");

        var importRes = _service.ImportFiles([srcZip, wrongFile], shadersDir, ContentCategory.ShaderPacks);
        Assert.Equal(1, importRes.ImportedCount);
        Assert.Single(importRes.SkippedMessages);

        var items = _service.Scan(shadersDir, ContentCategory.ShaderPacks);
        var shader = Assert.Single(items);
        Assert.True(shader.IsEnabled);

        // Disable
        _service.SetEnabled(shader, false);
        Assert.False(shader.IsEnabled);
        Assert.EndsWith(".zip.disabled", shader.FullPath);
        Assert.True(File.Exists(shader.FullPath));

        // Re-enable
        _service.SetEnabled(shader, true);
        Assert.True(shader.IsEnabled);
        Assert.EndsWith(".zip", shader.FullPath);
        Assert.True(File.Exists(shader.FullPath));

        // Delete
        _service.Delete(shader);
        Assert.False(File.Exists(shader.FullPath));
    }

    private static void CreateZip(string path, params (string EntryName, string Content)[] entries)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, content) in entries)
        {
            var entry = zip.CreateEntry(name);
            using var sw = new StreamWriter(entry.Open());
            sw.Write(content);
        }
    }
}
