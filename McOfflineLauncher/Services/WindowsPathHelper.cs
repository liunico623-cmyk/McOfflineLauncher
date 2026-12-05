using System.Runtime.InteropServices;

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
    /// (for example, Chinese folder names on a Western European Cp1252 Windows system) into a
    /// Windows 8.3 short path so java.exe's native CLI launcher does not corrupt it into "???".
    /// If the path is already representable in the system ANSI code page, returns it unchanged.
    /// </summary>
    public static string ToJavaSafePath(string fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath) || CanEncodeInSystemAnsi(fullPath))
        {
            return fullPath;
        }

        // Walk up to the longest existing file or directory so GetShortPathNameW succeeds
        // even for paths whose leaf folder (e.g. "natives") hasn't been created yet.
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
    /// Returns an ANSI-safe directory for loading native DLLs via OpenJDK's System.load().
    /// Note: OpenJDK's NativeLibraries.load() calls File.getCanonicalPath() (which expands 8.3 short paths
    /// back to Unicode) and then converts to the system ANSI code page (sun.jnu.encoding).
    /// Therefore, when <paramref name="nativesDir"/> cannot be encoded in the system ANSI code page,
    /// we mirror native DLLs into a pure-ASCII temp directory so LoadLibrary never sees "???".
    /// </summary>
    public static string GetAnsiSafeNativeRuntimeDirectory(string nativesDir)
    {
        if (CanEncodeInSystemAnsi(nativesDir))
        {
            return nativesDir;
        }

        byte[] hash = System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(nativesDir.ToLowerInvariant()));
        string shortId = Convert.ToHexString(hash)[..12].ToLowerInvariant();
        string tempFallback = Path.Combine(Path.GetTempPath(), "McOfflineLauncher", "natives", shortId);
        return CanEncodeInSystemAnsi(tempFallback) ? tempFallback : ToJavaSafePath(nativesDir);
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
