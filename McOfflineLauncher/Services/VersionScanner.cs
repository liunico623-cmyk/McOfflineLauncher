using System.Text.Json;
using McOfflineLauncher.Models;

namespace McOfflineLauncher.Services;

public sealed class VersionScanner
{
    private readonly VersionResolver _resolver = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    /// <summary>
    /// Scans &lt;minecraftDirectory&gt;\versions\&lt;name&gt;\&lt;name&gt;.json.
    /// Does not require &lt;name&gt;.jar to exist. Compatible with Vanilla, Forge, NeoForge, and Fabric.
    /// </summary>
    public List<VersionSummary> Scan(string minecraftDirectory)
    {
        var results = new List<VersionSummary>();
        if (string.IsNullOrWhiteSpace(minecraftDirectory))
        {
            return results;
        }

        string versionsDir = Path.Combine(minecraftDirectory, "versions");
        if (!Directory.Exists(versionsDir))
        {
            return results;
        }

        foreach (string dir in Directory.EnumerateDirectories(versionsDir))
        {
            string versionName = Path.GetFileName(dir);
            if (string.IsNullOrWhiteSpace(versionName))
            {
                continue;
            }

            string jsonPath = Path.Combine(dir, $"{versionName}.json");
            if (!File.Exists(jsonPath))
            {
                continue;
            }

            VersionManifestJson? raw;
            try
            {
                raw = JsonSerializer.Deserialize<VersionManifestJson>(File.ReadAllText(jsonPath), JsonOptions);
            }
            catch
            {
                // Invalid JSON is not a valid Minecraft version
                continue;
            }

            if (raw is null ||
                (string.IsNullOrWhiteSpace(raw.Id) &&
                 string.IsNullOrWhiteSpace(raw.MainClass) &&
                 string.IsNullOrWhiteSpace(raw.InheritsFrom)))
            {
                continue;
            }

            var summary = new VersionSummary
            {
                Name = versionName,
                Id = string.IsNullOrWhiteSpace(raw.Id) ? versionName : raw.Id,
                Type = string.IsNullOrWhiteSpace(raw.Type) ? "release" : raw.Type,
                JsonPath = jsonPath,
                InheritsFrom = raw.InheritsFrom
            };

            try
            {
                var resolved = _resolver.Resolve(minecraftDirectory, versionName);
                summary.RequiredJavaMajor = resolved.RequiredJavaMajor;
                summary.IsJavaMajorDefaulted = resolved.IsJavaMajorDefaulted;
                summary.Type = resolved.Type;
            }
            catch (Exception ex)
            {
                summary.RequiredJavaMajor = raw.JavaVersion?.MajorVersion ?? 8;
                summary.IsJavaMajorDefaulted = raw.JavaVersion?.MajorVersion is null;
                summary.ParseWarning = ex.Message;
            }

            results.Add(summary);
        }

        return results
            .OrderBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }
}
