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

    private readonly string _localBaseDirectory;
    private readonly string _userConfigDirectory;

    public ConfigService(string? localBaseDirectory = null, string? userConfigDirectory = null)
    {
        _localBaseDirectory = string.IsNullOrWhiteSpace(localBaseDirectory)
            ? AppContext.BaseDirectory
            : localBaseDirectory;
        _userConfigDirectory = string.IsNullOrWhiteSpace(userConfigDirectory)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "McOfflineLauncher")
            : userConfigDirectory;
    }

    public string ConfigFilePath => Path.Combine(_localBaseDirectory, "launcher_config.json");
    public string UserConfigFilePath => Path.Combine(_userConfigDirectory, "launcher_config.json");

    public LauncherConfig Load()
    {
        LauncherConfig config = LoadBestAvailableConfig();

        if (string.IsNullOrWhiteSpace(config.MinecraftDirectory) || !Directory.Exists(config.MinecraftDirectory))
        {
            config.MinecraftDirectory = DetectDefaultMinecraftDirectory();
        }

        if (string.IsNullOrWhiteSpace(config.PlayerName))
        {
            config.PlayerName = "Player";
        }

        if (config.MemoryMb < 512)
        {
            config.MemoryMb = 2048;
        }

        config.CustomJavaPaths ??= [];
        return config;
    }

    public void Save(LauncherConfig config)
    {
        string json;
        try
        {
            json = JsonSerializer.Serialize(config, JsonOptions);
        }
        catch
        {
            return;
        }

        // 1. Save beside the exe (AppContext.BaseDirectory\launcher_config.json)
        TryWriteText(ConfigFilePath, json);

        // 2. Also sync to %APPDATA%\McOfflineLauncher\launcher_config.json so moving the single exe
        //    to another folder (or placing it in a read-only directory) still remembers last settings.
        if (!string.Equals(ConfigFilePath, UserConfigFilePath, StringComparison.OrdinalIgnoreCase))
        {
            TryWriteText(UserConfigFilePath, json);
        }
    }

    private LauncherConfig LoadBestAvailableConfig()
    {
        bool hasLocal = File.Exists(ConfigFilePath);
        bool hasUser = File.Exists(UserConfigFilePath);

        // Order candidates by newest modification time so moving the exe to a new folder
        // (or back to an older folder) always restores the most recent saved settings.
        var candidates = new List<string>(2);
        if (hasLocal && hasUser)
        {
            DateTime localTime = File.GetLastWriteTimeUtc(ConfigFilePath);
            DateTime userTime = File.GetLastWriteTimeUtc(UserConfigFilePath);
            if (localTime >= userTime)
            {
                candidates.Add(ConfigFilePath);
                candidates.Add(UserConfigFilePath);
            }
            else
            {
                candidates.Add(UserConfigFilePath);
                candidates.Add(ConfigFilePath);
            }
        }
        else if (hasLocal)
        {
            candidates.Add(ConfigFilePath);
        }
        else if (hasUser)
        {
            candidates.Add(UserConfigFilePath);
        }

        foreach (string path in candidates)
        {
            try
            {
                string json = File.ReadAllText(path);
                var parsed = JsonSerializer.Deserialize<LauncherConfig>(json, JsonOptions);
                if (parsed is not null)
                {
                    return parsed;
                }
            }
            catch
            {
                // Try fallback config file if primary is corrupted
            }
        }

        return new LauncherConfig();
    }

    private static void TryWriteText(string filePath, string content)
    {
        try
        {
            string? dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(filePath, content);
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
