using System.Runtime.InteropServices;

namespace McOfflineLauncher.Services;

public static class SystemMemoryHelper
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint DwLength;
        public uint DwMemoryLoad;
        public ulong UllTotalPhys;
        public ulong UllAvailPhys;
        public ulong UllTotalPageFile;
        public ulong UllAvailPageFile;
        public ulong UllTotalVirtual;
        public ulong UllAvailVirtual;
        public ulong UllAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx lpBuffer);

    public static int GetTotalPhysicalMemoryMb()
    {
        try
        {
            var status = new MemoryStatusEx { DwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
            if (GlobalMemoryStatusEx(ref status) && status.UllTotalPhys > 0)
            {
                return (int)Math.Min(int.MaxValue, status.UllTotalPhys / (1024UL * 1024UL));
            }
        }
        catch
        {
            // Fallback below
        }

        long gcMem = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        return gcMem > 0 ? (int)Math.Min(int.MaxValue, gcMem / (1024L * 1024L)) : 8192;
    }

    public static int GetAvailablePhysicalMemoryMb()
    {
        try
        {
            var status = new MemoryStatusEx { DwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
            if (GlobalMemoryStatusEx(ref status))
            {
                return (int)Math.Min(int.MaxValue, status.UllAvailPhys / (1024UL * 1024UL));
            }
        }
        catch
        {
            // Fallback below
        }

        return 0;
    }

    /// <summary>
    /// Computes the memory slider maximum aligned to 512 MB step based on physical RAM.
    /// </summary>
    public static int GetMemorySliderMaxMb()
    {
        int totalMb = GetTotalPhysicalMemoryMb();
        int aligned = (totalMb / 512) * 512;
        return Math.Max(2048, aligned);
    }
}
