using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace McOfflineLauncher.Services;

public sealed record MemoryTrimReport(
    int BeforeAvailableMb,
    int AfterAvailableMb,
    int TrimmedProcessCount)
{
    public int ReleasedMb => Math.Max(0, AfterAvailableMb - BeforeAvailableMb);
}

public static class SystemOptimizationService
{
    private const string UserGpuPreferencesSubKey = @"Software\Microsoft\DirectX\UserGpuPreferences";
    private const string HighPerformanceGpuValue = "GpuPreference=2;";

    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint ProcessSetQuota = 0x0100;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyWorkingSet(IntPtr hProcess);

    /// <summary>
    /// Configures Windows per-user DirectX/OpenGL Graphics Preference (HKCU\Software\Microsoft\DirectX\UserGpuPreferences)
    /// to "High Performance" (GpuPreference=2;) for both java.exe and sibling javaw.exe.
    /// Requires no administrator privileges.
    /// </summary>
    public static (bool Success, List<string> ConfiguredPaths, string? ErrorMessage) ApplyHighPerformanceGpuPreference(
        string javaExecutablePath,
        string? registrySubKeyOverride = null)
    {
        var configured = new List<string>();
        if (string.IsNullOrWhiteSpace(javaExecutablePath))
        {
            return (false, configured, "Java 路径为空，无法设置高性能显卡。");
        }

        try
        {
            var targets = ResolveJavaExecutablePair(javaExecutablePath);
            string subKey = string.IsNullOrWhiteSpace(registrySubKeyOverride)
                ? UserGpuPreferencesSubKey
                : registrySubKeyOverride;

            using RegistryKey? key = Registry.CurrentUser.CreateSubKey(subKey, writable: true);
            if (key is null)
            {
                return (false, configured, "无法打开当前用户显卡偏好注册表项。");
            }

            foreach (string path in targets)
            {
                key.SetValue(path, HighPerformanceGpuValue, RegistryValueKind.String);
                configured.Add(path);
            }

            return (configured.Count > 0, configured, null);
        }
        catch (Exception ex)
        {
            return (false, configured, ex.Message);
        }
    }

    internal static List<string> ResolveJavaExecutablePair(string javaExecutablePath)
    {
        var results = new List<string>();
        string full = Path.GetFullPath(javaExecutablePath);
        results.Add(full);

        string? dir = Path.GetDirectoryName(full);
        string fileName = Path.GetFileName(full);
        if (!string.IsNullOrEmpty(dir))
        {
            string? sibling = fileName.Equals("java.exe", StringComparison.OrdinalIgnoreCase)
                ? Path.Combine(dir, "javaw.exe")
                : fileName.Equals("javaw.exe", StringComparison.OrdinalIgnoreCase)
                    ? Path.Combine(dir, "java.exe")
                    : null;

            if (!string.IsNullOrEmpty(sibling) && File.Exists(sibling) &&
                !results.Contains(sibling, StringComparer.OrdinalIgnoreCase))
            {
                results.Add(sibling);
            }
        }

        return results;
    }

    /// <summary>
    /// Safely trims unused working-set pages of the launcher and user-accessible background processes
    /// before launching Minecraft to maximize immediately available physical RAM.
    /// Does not terminate any process and requires no administrator privileges.
    /// </summary>
    public static MemoryTrimReport TrimMemoryBeforeLaunch()
    {
        int beforeAvail = SystemMemoryHelper.GetAvailablePhysicalMemoryMb();

        // Compact launcher's own managed heap first
        try
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        }
        catch
        {
            // Ignore GC errors
        }

        int trimmedCount = 0;
        Process[] processes;
        try
        {
            processes = Process.GetProcesses();
        }
        catch
        {
            processes = [];
        }

        foreach (var proc in processes)
        {
            try
            {
                int pid = proc.Id;
                if (pid <= 4)
                {
                    continue;
                }

                string name = proc.ProcessName;
                if (name.Equals("java", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("javaw", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                IntPtr handle = OpenProcess(ProcessSetQuota | ProcessQueryLimitedInformation, false, pid);
                if (handle == IntPtr.Zero)
                {
                    continue;
                }

                try
                {
                    if (EmptyWorkingSet(handle))
                    {
                        trimmedCount++;
                    }
                }
                finally
                {
                    CloseHandle(handle);
                }
            }
            catch
            {
                // Skip protected or exited processes silently
            }
            finally
            {
                proc.Dispose();
            }
        }

        int afterAvail = SystemMemoryHelper.GetAvailablePhysicalMemoryMb();
        return new MemoryTrimReport(beforeAvail, afterAvail, trimmedCount);
    }
}
