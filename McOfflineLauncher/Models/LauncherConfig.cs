namespace McOfflineLauncher.Models;

public sealed class LauncherConfig
{
    public string MinecraftDirectory { get; set; } = string.Empty;
    public string SelectedVersion { get; set; } = string.Empty;
    public string SelectedJavaPath { get; set; } = string.Empty;
    public List<string> CustomJavaPaths { get; set; } = [];
    public string PlayerName { get; set; } = "Player";
    public int MemoryMb { get; set; } = 2048;
    public MemoryOptimizationMode MemoryOptimization { get; set; } = MemoryOptimizationMode.Auto;
    public bool VersionIsolation { get; set; }
    public bool UseJavaw { get; set; } = true;
}
