using System.Text.Json;
using McOfflineLauncher.Models;

namespace McOfflineLauncher.Services;

public sealed class ConfigService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _baseDirectory;

    public ConfigService(string? baseDirectory = null)
    {
        _baseDirectory = string.IsNullOrWhiteSpace(baseDirectory)
            ? AppContext.BaseDirectory
            : baseDirectory;
    }

    public string ConfigFilePath => Path.Combine(_baseDirectory, "launcher_config.json");

    public LauncherConfig Load()
    {
        LauncherConfig config;
        try
        {
            if (File.Exists(ConfigFilePath))
            {
                string json = File.ReadAllText(ConfigFilePath);
                config = JsonSerializer.Deserialize<LauncherConfig>(json, JsonOptions) ?? new LauncherConfig();
            }
            else
            {
                config = new LauncherConfig();
            }
        }
        catch
        {
            config = new LauncherConfig();
        }

        if (string.IsNullOrWhiteSpace(config.MinecraftDirectory) || !Directory.Exists(config.MinecraftDirectory))
        {
            config.MinecraftDirectory = DetectDefaultMinecraftDirectory();
        }

        if (string.IsNullOrWhiteSpace(config.PlayerName))
        {
            config.PlayerName = "Player";
        }

        config.RecentPlayerNames = PlayerHistoryHelper.Normalize(config.RecentPlayerNames, config.PlayerName);

        if (config.MemoryMb < 512)
        {
            config.MemoryMb = 2048;
        }

        if (config.WindowWidth <= 0)
        {
            config.WindowWidth = 1280;
        }

        if (config.WindowHeight <= 0)
        {
            config.WindowHeight = 720;
        }

        config.CustomJvmArguments ??= string.Empty;
        config.CustomJavaPaths ??= [];
        return config;
    }

    public void Save(LauncherConfig config)
    {
        try
        {
            string? dir = Path.GetDirectoryName(ConfigFilePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string json = JsonSerializer.Serialize(config, JsonOptions);
            File.WriteAllText(ConfigFilePath, json);
        }
        catch
        {
            // Do not crash UI if directory is read-only
        }
    }

    /// <summary>
    /// Detects default .minecraft directory in order:
    /// 1. &lt;AppContext.BaseDirectory&gt;\.minecraft
    /// 2. %APPDATA%\.minecraft
    /// </summary>
    public static string DetectDefaultMinecraftDirectory()
    {
        string localMc = Path.Combine(AppContext.BaseDirectory, ".minecraft");
        if (Directory.Exists(localMc))
        {
            return localMc;
        }

        string appDataMc = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            ".minecraft");
        if (Directory.Exists(appDataMc))
        {
            return appDataMc;
        }

        return appDataMc;
    }
}
