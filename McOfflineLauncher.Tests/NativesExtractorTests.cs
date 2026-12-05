using System.IO.Compression;
using McOfflineLauncher.Models;
using McOfflineLauncher.Services;
using Xunit;

namespace McOfflineLauncher.Tests;

public sealed class NativesExtractorTests : IDisposable
{
    private readonly string _tempDir;

    public NativesExtractorTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"mc_natives_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Fact]
    public void ExtractAll_BlocksPathTraversal_RespectsExclude_AndHandlesLockedFileGracefully()
    {
        string jarPath = Path.Combine(_tempDir, "test-natives-windows.jar");
        string nativesDir = Path.Combine(_tempDir, "natives");
        Directory.CreateDirectory(nativesDir);

        using (var archive = ZipFile.Open(jarPath, ZipArchiveMode.Create))
        {
            WriteZipEntry(archive, "good.dll", "good-bytes");
            WriteZipEntry(archive, "locked.dll", "new-locked-bytes");
            WriteZipEntry(archive, "excluded/skip.dll", "skip-bytes");
            WriteZipEntry(archive, "META-INF/meta.dll", "meta-bytes");
            WriteZipEntry(archive, "windows/x86/bad32.dll", "x86-bytes");
            WriteZipEntry(archive, "../../evil.dll", "evil-bytes");
        }

        // Pre-create and lock locked.dll to verify locked file doesn't crash extraction
        string lockedPath = Path.Combine(nativesDir, "locked.dll");
        File.WriteAllText(lockedPath, "existing-locked");
        using var lockStream = new FileStream(lockedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var warnings = NativesExtractor.ExtractAll(
            [new NativeLibraryItem { JarPath = jarPath, ExcludePrefixes = ["excluded/"] }],
            nativesDir);

        Assert.True(File.Exists(Path.Combine(nativesDir, "good.dll")));
        Assert.False(File.Exists(Path.Combine(nativesDir, "skip.dll")));
        Assert.False(File.Exists(Path.Combine(nativesDir, "meta.dll")));
        Assert.False(File.Exists(Path.Combine(nativesDir, "bad32.dll")));
        Assert.False(File.Exists(Path.Combine(nativesDir, "evil.dll")));
        Assert.False(File.Exists(Path.GetFullPath(Path.Combine(nativesDir, "../../evil.dll"))));

        // Both traversal warning and locked-file warning recorded without throwing
        Assert.Contains(warnings, w => w.Contains("路径穿越"));
        Assert.Contains(warnings, w => w.Contains("被占用"));
    }

    private static void WriteZipEntry(ZipArchive archive, string entryName, string content)
    {
        var entry = archive.CreateEntry(entryName);
        using var writer = new StreamWriter(entry.Open());
        writer.Write(content);
    }
}
