using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace McOfflineLauncher.Services;

public static class WindowsPathHelper
{
    private const uint CpAcp = 0;
    private const uint WcNoBestFitChars = 0x00000400;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int WideCharToMultiByte(
        uint codePage,
        uint dwFlags,
        string lpWideCharStr,
        int cchWideChar,
        byte[]? lpMultiByteStr,
        int cbMultiByte,
        IntPtr lpDefaultChar,
        [MarshalAs(UnmanagedType.Bool)] out bool lpUsedDefaultChar);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetShortPathNameW(
        string lpszLongPath,
        [Out] char[] lpszShortPath,
        uint cchBuffer);

    /// <summary>
    /// Returns true if all characters in <paramref name="text"/> can be losslessly represented
    /// in the current Windows ANSI code page (used by OpenJDK's native java.exe argv parser).
    /// </summary>
    public static bool CanEncodeInSystemAnsi(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return true;
        }

        int len = WideCharToMultiByte(CpAcp, WcNoBestFitChars, text, text.Length, null, 0, IntPtr.Zero, out bool usedDefault);
        return len > 0 && !usedDefault;
    }

    /// <summary>
    /// Converts a path containing characters unrepresentable in the current Windows ANSI code page
    /// into a Windows 8.3 short path if the volume supports 8.3 names.
    /// </summary>
    public static string ToJavaSafePath(string fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath) || CanEncodeInSystemAnsi(fullPath))
        {
            return fullPath;
        }

        var trailingSegments = new Stack<string>();
        string? probe = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        while (!string.IsNullOrEmpty(probe) && !File.Exists(probe) && !Directory.Exists(probe))
        {
            string? leaf = Path.GetFileName(probe);
            string? parent = Path.GetDirectoryName(probe);
            if (string.IsNullOrEmpty(leaf) || string.IsNullOrEmpty(parent) || parent == probe)
            {
                return fullPath;
            }

            trailingSegments.Push(leaf);
            probe = parent;
        }

        if (string.IsNullOrEmpty(probe))
        {
            return fullPath;
        }

        string shortPrefix = GetShortPath(probe);
        if (string.IsNullOrEmpty(shortPrefix))
        {
            return fullPath;
        }

        string rebuilt = shortPrefix;
        while (trailingSegments.Count > 0)
        {
            rebuilt = Path.Combine(rebuilt, trailingSegments.Pop());
        }

        return rebuilt;
    }

    /// <summary>
    /// Ensures a directory path is ANSI-safe for Java argv even on non-system drives (e.g. E: / exFAT)
    /// where NTFS 8.3 short filenames are disabled:
    /// 1. Returns original path if already ANSI-safe.
    /// 2. Tries Windows 8.3 short path.
    /// 3. Falls back to creating a pure-ASCII NTFS Directory Junction under %TEMP%\McOfflineLauncher\links\.
    /// </summary>
    public static string ToJavaSafeDirectoryPath(string fullDirPath)
    {
        if (string.IsNullOrWhiteSpace(fullDirPath))
        {
            return fullDirPath;
        }

        string shortCandidate = ToJavaSafePath(fullDirPath);
        if (CanEncodeInSystemAnsi(shortCandidate))
        {
            return shortCandidate;
        }

        try
        {
            Directory.CreateDirectory(fullDirPath);
            string linksRoot = Path.Combine(Path.GetTempPath(), "McOfflineLauncher", "links");
            if (!CanEncodeInSystemAnsi(linksRoot))
            {
                return shortCandidate;
            }

            Directory.CreateDirectory(linksRoot);
            string linkPath = Path.Combine(linksRoot, ComputeShortHash(fullDirPath));
            if (EnsureDirectoryJunction(linkPath, fullDirPath))
            {
                return linkPath;
            }
        }
        catch
        {
            // Fallback to shortCandidate
        }

        return shortCandidate;
    }

    /// <summary>
    /// Ensures a JAR / file path is ANSI-safe for Java -cp even on non-system drives without 8.3 names:
    /// 1. Returns original or 8.3 short path if ANSI-safe.
    /// 2. If only parent directories have non-ANSI characters (filename is ASCII), links the parent directory via junction.
    /// 3. If the filename itself contains non-ANSI characters (e.g. "云落生存整合包.jar" on E:), incrementally mirrors
    ///    that single JAR into a pure-ASCII cache file under %TEMP%\McOfflineLauncher\jars\ so Fabric/Forge/Vanilla
    ///    never hit InvalidPathException ("Illegal char &lt;?&gt;").
    /// </summary>
    public static string ToJavaSafeFilePath(string fullFilePath, List<string>? warnings = null)
    {
        if (string.IsNullOrWhiteSpace(fullFilePath))
        {
            return fullFilePath;
        }

        string shortCandidate = ToJavaSafePath(fullFilePath);
        if (CanEncodeInSystemAnsi(shortCandidate))
        {
            return shortCandidate;
        }

        string fileName = Path.GetFileName(fullFilePath);
        string? parentDir = Path.GetDirectoryName(fullFilePath);

        // Case A: filename itself is ANSI-safe, only an ancestor folder has non-ANSI characters
        if (!string.IsNullOrEmpty(parentDir) && CanEncodeInSystemAnsi(fileName))
        {
            string safeParent = ToJavaSafeDirectoryPath(parentDir);
            string combined = Path.Combine(safeParent, fileName);
            if (CanEncodeInSystemAnsi(combined) && File.Exists(combined))
            {
                return combined;
            }
        }

        // Case B: filename itself has non-ANSI characters and drive has no 8.3 short names -> mirror to ASCII temp cache
        if (!File.Exists(fullFilePath))
        {
            return shortCandidate;
        }

        try
        {
            string jarsRoot = Path.Combine(Path.GetTempPath(), "McOfflineLauncher", "jars");
            if (!CanEncodeInSystemAnsi(jarsRoot))
            {
                return shortCandidate;
            }

            Directory.CreateDirectory(jarsRoot);
            string ext = Path.GetExtension(fullFilePath);
            if (string.IsNullOrWhiteSpace(ext) || !CanEncodeInSystemAnsi(ext))
            {
                ext = ".jar";
            }

            string cachedPath = Path.Combine(jarsRoot, $"{ComputeShortHash(fullFilePath)}{ext}");
            var srcInfo = new FileInfo(fullFilePath);
            bool needCopy = true;
            if (File.Exists(cachedPath))
            {
                var dstInfo = new FileInfo(cachedPath);
                if (dstInfo.Length == srcInfo.Length &&
                    dstInfo.LastWriteTimeUtc == srcInfo.LastWriteTimeUtc)
                {
                    needCopy = false;
                }
            }

            if (needCopy)
            {
                File.Copy(fullFilePath, cachedPath, overwrite: true);
                File.SetLastWriteTimeUtc(cachedPath, srcInfo.LastWriteTimeUtc);
            }

            warnings?.Add($"检测到非 ANSI 文件路径且目标分区未启用 8.3 短名，已自动映射至兼容路径：{cachedPath}");
            return cachedPath;
        }
        catch
        {
            return shortCandidate;
        }
    }

    /// <summary>
    /// Returns an ANSI-safe directory for loading native DLLs via OpenJDK's System.load().
    /// </summary>
    public static string GetAnsiSafeNativeRuntimeDirectory(string nativesDir)
    {
        if (CanEncodeInSystemAnsi(nativesDir))
        {
            return nativesDir;
        }

        string tempFallback = Path.Combine(Path.GetTempPath(), "McOfflineLauncher", "natives", ComputeShortHash(nativesDir));
        return CanEncodeInSystemAnsi(tempFallback) ? tempFallback : ToJavaSafeDirectoryPath(nativesDir);
    }

    private static bool EnsureDirectoryJunction(string linkPath, string targetDir)
    {
        try
        {
            if (Directory.Exists(linkPath))
            {
                var info = new DirectoryInfo(linkPath);
                if (info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    if (string.Equals(info.LinkTarget?.TrimEnd('\\'), targetDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }

                    Directory.Delete(linkPath, recursive: false);
                }
                else
                {
                    return false;
                }
            }

            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("/c");
            psi.ArgumentList.Add("mklink");
            psi.ArgumentList.Add("/J");
            psi.ArgumentList.Add(linkPath);
            psi.ArgumentList.Add(targetDir);

            using var proc = Process.Start(psi);
            proc?.WaitForExit(3000);
            return Directory.Exists(linkPath);
        }
        catch
        {
            return false;
        }
    }

    private static string ComputeShortHash(string text)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(text.ToLowerInvariant()));
        return Convert.ToHexString(hash)[..12].ToLowerInvariant();
    }

    private static string GetShortPath(string existingPath)
    {
        uint required = GetShortPathNameW(existingPath, [], 0);
        if (required == 0)
        {
            return existingPath;
        }

        var buffer = new char[required];
        uint written = GetShortPathNameW(existingPath, buffer, required);
        if (written == 0 || written >= required)
        {
            return existingPath;
        }

        return new string(buffer, 0, (int)written);
    }
}
