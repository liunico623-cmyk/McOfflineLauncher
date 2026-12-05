using McOfflineLauncher.Models;

namespace McOfflineLauncher.Services;

public sealed record MemoryOptimizationResult(
    IReadOnlyList<string> Arguments,
    string EffectiveSummary,
    string? Warning = null);

public static class MemoryOptimizationProvider
{
    public static IReadOnlyList<MemoryOptimizationOption> GetUiOptions() =>
    [
        new(MemoryOptimizationMode.Auto, "自动推荐（按所选 Java 自动匹配最佳 GC）"),
        new(MemoryOptimizationMode.G1Gc, "G1GC 通用优化（稳健省内存，兼容 Java 8–25）"),
        new(MemoryOptimizationMode.ZgcLowLatency, "ZGC 低延迟优化（推荐 Java 21+ / 大整合包）"),
        new(MemoryOptimizationMode.Off, "关闭（使用 JVM 默认回收策略）")
    ];

    public static MemoryOptimizationResult Build(
        MemoryOptimizationMode mode,
        int memoryMb,
        int javaMajorVersion)
    {
        if (mode == MemoryOptimizationMode.Off)
        {
            return new MemoryOptimizationResult(
                Arguments: [],
                EffectiveSummary: "未启用（仅注入 -Xmx，使用 JVM 默认策略）");
        }

        int maxMb = Math.Max(512, memoryMb);
        int xmsMb = ComputeInitialHeapMb(maxMb);

        if (mode == MemoryOptimizationMode.Auto)
        {
            return javaMajorVersion >= 21
                ? BuildZgc(xmsMb, javaMajorVersion, isAutoSelected: true)
                : BuildG1(xmsMb, warning: null, isAutoSelected: true);
        }

        if (mode == MemoryOptimizationMode.ZgcLowLatency)
        {
            if (javaMajorVersion >= 21)
            {
                return BuildZgc(xmsMb, javaMajorVersion, isAutoSelected: false);
            }

            string javaLabel = javaMajorVersion > 0 ? $"Java {javaMajorVersion}" : "未知版本 Java";
            return BuildG1(
                xmsMb,
                warning: $"所选 {javaLabel} 低于 Java 21，不支持分代 ZGC，已自动回退为 G1GC 通用优化。",
                isAutoSelected: false);
        }

        return BuildG1(xmsMb, warning: null, isAutoSelected: false);
    }

    internal static int ComputeInitialHeapMb(int maxMb)
    {
        int half = maxMb / 2;
        int aligned = (half / 256) * 256;
        return Math.Clamp(aligned, 512, maxMb);
    }

    private static MemoryOptimizationResult BuildG1(int xmsMb, string? warning, bool isAutoSelected)
    {
        string[] args =
        [
            $"-Xms{xmsMb}M",
            "-XX:+UnlockExperimentalVMOptions",
            "-XX:+UseG1GC",
            "-XX:G1NewSizePercent=20",
            "-XX:G1ReservePercent=20",
            "-XX:MaxGCPauseMillis=50",
            "-XX:G1HeapRegionSize=32M"
        ];

        string prefix = isAutoSelected ? "自动匹配 → " : string.Empty;
        return new MemoryOptimizationResult(
            Arguments: args,
            EffectiveSummary: $"{prefix}G1GC 通用优化（初始堆 {xmsMb}M + 50ms 停顿控制）",
            Warning: warning);
    }

    private static MemoryOptimizationResult BuildZgc(int xmsMb, int javaMajorVersion, bool isAutoSelected)
    {
        var args = new List<string>
        {
            $"-Xms{xmsMb}M",
            "-XX:+UseZGC"
        };

        string desc;
        if (javaMajorVersion >= 25)
        {
            args.Add("-XX:+UseCompactObjectHeaders");
            args.Add("-XX:+UseStringDeduplication");
            desc = $"分代 ZGC + 紧凑对象头 + 字符串去重（Java {javaMajorVersion} 低延迟低占用，初始堆 {xmsMb}M）";
        }
        else if (javaMajorVersion >= 23)
        {
            args.Add("-XX:+UseStringDeduplication");
            desc = $"分代 ZGC + 字符串去重（Java {javaMajorVersion} 低延迟，初始堆 {xmsMb}M）";
        }
        else
        {
            args.Add("-XX:+ZGenerational");
            args.Add("-XX:+UseStringDeduplication");
            desc = $"分代 ZGC + 字符串去重（Java {javaMajorVersion} 低延迟，初始堆 {xmsMb}M）";
        }

        string prefix = isAutoSelected ? "自动匹配 → " : string.Empty;
        return new MemoryOptimizationResult(
            Arguments: args,
            EffectiveSummary: $"{prefix}{desc}");
    }
}
