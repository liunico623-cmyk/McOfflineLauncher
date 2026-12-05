using System.IO.Compression;
using McOfflineLauncher.Models;

namespace McOfflineLauncher.Services;

public static class NativesExtractor
{
    private static readonly string[] DisallowedArchSegments = ["x86", "arm64", "aarch64", "linux", "macos", "osx"];

    public static List<string> ExtractAll(
        IEnumerable<NativeLibraryItem> nativeJars,
        string nativesDirectory)
    {
        var warnings = new List<string>();
        Directory.CreateDirectory(nativesDirectory);

        string fullNativesDir = Path.GetFullPath(nativesDirectory);
        string fullNativesDirWithSep = fullNativesDir.EndsWith(Path.DirectorySeparatorChar)
            ? fullNativesDir
            : fullNativesDir + Path.DirectorySeparatorChar;

        // Best-effort cleanup of stale .dll files; ignore locked files instead of crashing
        CleanupOldNatives(fullNativesDir, warnings);

        foreach (var item in nativeJars)
        {
            if (!File.Exists(item.JarPath))
            {
                warnings.Add($"未找到原生库文件，已跳过解压：{item.JarPath}");
                continue;
            }

            try
            {
                using var archive = ZipFile.OpenRead(item.JarPath);
                foreach (var entry in archive.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name) ||
                        entry.FullName.EndsWith('/') ||
                        entry.FullName.EndsWith('\\'))
                    {
                        continue;
                    }

                    string normalizedEntry = entry.FullName.Replace('\\', '/');

                    if (!IsSafeZipEntryPath(normalizedEntry, fullNativesDir, fullNativesDirWithSep))
                    {
                        warnings.Add($"已拦截疑似路径穿越的压缩包条目：{entry.FullName}（来源：{Path.GetFileName(item.JarPath)}）");
                        continue;
                    }

                    if (IsExcluded(normalizedEntry, item.ExcludePrefixes))
                    {
                        continue;
                    }

                    if (ContainsDisallowedArchSegment(normalizedEntry))
                    {
                        continue;
                    }

                    if (!entry.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string targetFileName = Path.GetFileName(entry.Name);
                    string targetPath = Path.GetFullPath(Path.Combine(fullNativesDir, targetFileName));
                    if (!targetPath.StartsWith(fullNativesDirWithSep, StringComparison.OrdinalIgnoreCase))
                    {
                        warnings.Add($"已拦截非法目标路径：{targetPath}");
                        continue;
                    }

                    try
                    {
                        using var src = entry.Open();
                        using var dst = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.Read);
                        src.CopyTo(dst);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        warnings.Add($"原生库文件可能被占用，无法覆盖（已跳过）：{targetPath} ({ex.Message})");
                    }
                }
            }
            catch (Exception ex)
            {
                warnings.Add($"解压原生库失败：{item.JarPath} ({ex.Message})");
            }
        }

        return warnings;
    }

    private static void CleanupOldNatives(string fullNativesDir, List<string> warnings)
    {
        try
        {
            foreach (string file in Directory.EnumerateFiles(fullNativesDir, "*.dll", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    File.Delete(file);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    warnings.Add($"旧原生库文件被占用，未能清理（已保留）：{file} ({ex.Message})");
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            warnings.Add($"枚举旧原生库目录失败：{ex.Message}");
        }
    }

    internal static bool IsSafeZipEntryPath(string normalizedEntry, string fullRootDir, string fullRootDirWithSep)
    {
        if (string.IsNullOrWhiteSpace(normalizedEntry))
        {
            return false;
        }

        if (normalizedEntry.StartsWith('/') || normalizedEntry.StartsWith('\\'))
        {
            return false;
        }

        string[] segments = normalizedEntry.Split('/', StringSplitOptions.RemoveEmptyEntries);
        foreach (string seg in segments)
        {
            if (seg == ".." || seg.Contains(':'))
            {
                return false;
            }
        }

        string combined = Path.GetFullPath(Path.Combine(fullRootDir, normalizedEntry.Replace('/', Path.DirectorySeparatorChar)));
        return combined.StartsWith(fullRootDirWithSep, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsExcluded(string normalizedEntry, IReadOnlyList<string> excludePrefixes)
    {
        if (normalizedEntry.StartsWith("META-INF/", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        foreach (string prefix in excludePrefixes)
        {
            if (string.IsNullOrWhiteSpace(prefix))
            {
                continue;
            }

            string normPrefix = prefix.Replace('\\', '/');
            if (normalizedEntry.StartsWith(normPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsDisallowedArchSegment(string normalizedEntry)
    {
        string[] segments = normalizedEntry.Split('/', StringSplitOptions.RemoveEmptyEntries);
        // Check directory segments (exclude the file name itself, so OpenAL32.dll etc. aren't falsely skipped)
        for (int i = 0; i < segments.Length - 1; i++)
        {
            string seg = segments[i].ToLowerInvariant();
            if (DisallowedArchSegments.Contains(seg))
            {
                return true;
            }
        }

        return false;
    }
}
