namespace McOfflineLauncher.Models;

public sealed class LauncherConfig
{
    public string MinecraftDirectory { get; set; } = string.Empty;
    public string SelectedVersion { get; set; } = string.Empty;
    public string SelectedJavaPath { get; set; } = string.Empty;
    public bool AutoSelectJava { get; set; } = true;
    public List<string> CustomJavaPaths { get; set; } = [];
    public string PlayerName { get; set; } = "Player";
    public List<string> RecentPlayerNames { get; set; } = [];
    public int MemoryMb { get; set; } = 2048;
    public MemoryOptimizationMode MemoryOptimization { get; set; } = MemoryOptimizationMode.Auto;
    public string CustomJvmArguments { get; set; } = string.Empty;
    public bool UseCustomResolution { get; set; }
    public int WindowWidth { get; set; } = 1280;
    public int WindowHeight { get; set; } = 720;
    public bool MinimizeOnLaunch { get; set; }
    public bool PreferHighPerformanceGpu { get; set; } = true;
    public bool OptimizeMemoryBeforeLaunch { get; set; }
    public bool VersionIsolation { get; set; }
    public bool UseJavaw { get; set; } = true;
}
