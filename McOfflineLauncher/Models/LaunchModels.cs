namespace McOfflineLauncher.Models;

public sealed class LaunchRequest
{
    public string MinecraftDirectory { get; set; } = string.Empty;
    public string VersionName { get; set; } = string.Empty;
    public JavaInfo Java { get; set; } = new();
    public bool UseJavaw { get; set; } = true;
    public string PlayerName { get; set; } = "Player";
    public int MemoryMb { get; set; } = 2048;
    public MemoryOptimizationMode MemoryOptimization { get; set; } = MemoryOptimizationMode.Off;
    public string CustomJvmArguments { get; set; } = string.Empty;
    public bool UseCustomResolution { get; set; }
    public int WindowWidth { get; set; } = 1280;
    public int WindowHeight { get; set; } = 720;
    public bool VersionIsolation { get; set; }
    public string LauncherName { get; set; } = "McOfflineLauncher";
    public string LauncherVersion { get; set; } = "1.0.0";
}

public sealed class NativeLibraryItem
{
    public string JarPath { get; set; } = string.Empty;
    public List<string> ExcludePrefixes { get; set; } = [];
}

public sealed class LaunchPlan
{
    public string ExecutablePath { get; set; } = string.Empty;
    public string WorkingDirectory { get; set; } = string.Empty;
    public string GameDirectory { get; set; } = string.Empty;
    public string NativesDirectory { get; set; } = string.Empty;
    public string NativeRuntimeDirectory { get; set; } = string.Empty;
    public string MainClass { get; set; } = string.Empty;
    public string OfflineUuid { get; set; } = string.Empty;
    public string MainJarPath { get; set; } = string.Empty;
    public string AssetIndexPath { get; set; } = string.Empty;
    public List<string> ClasspathEntries { get; set; } = [];
    public List<NativeLibraryItem> NativeJars { get; set; } = [];
    public List<string> Arguments { get; set; } = [];
    public List<string> MissingFiles { get; set; } = [];
    public List<string> Warnings { get; set; } = [];
    public int RequiredJavaMajor { get; set; } = 8;
}
