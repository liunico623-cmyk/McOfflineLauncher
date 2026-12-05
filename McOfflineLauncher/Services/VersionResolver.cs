using System.Text.Json;
using McOfflineLauncher.Models;

namespace McOfflineLauncher.Services;

public sealed class VersionResolutionException(string message, Exception? inner = null)
    : Exception(message, inner);

public sealed class VersionResolver
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public ResolvedVersion Resolve(string minecraftDirectory, string versionName)
    {
        var chain = new List<(string Name, VersionManifestJson Manifest)>();
        var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        LoadChain(minecraftDirectory, versionName, chain, visiting);

        // chain is currently [child, parent, grandparent...].
        // Merge from root parent down to child so child overrides scalar fields
        // and appends arguments after parent.
        var resolved = new ResolvedVersion
        {
            VersionName = versionName,
            InheritanceChain = chain.Select(x => x.Name).ToList()
        };

        int? effectiveJavaMajor = null;

        for (int i = chain.Count - 1; i >= 0; i--)
        {
            var (name, manifest) = chain[i];

            if (!string.IsNullOrWhiteSpace(manifest.Id))
            {
                resolved.Id = manifest.Id;
            }

            if (!string.IsNullOrWhiteSpace(manifest.Type))
            {
                resolved.Type = manifest.Type;
            }

            if (!string.IsNullOrWhiteSpace(manifest.Jar))
            {
                resolved.JarField = manifest.Jar;
            }

            if (!string.IsNullOrWhiteSpace(manifest.MainClass))
            {
                resolved.MainClass = manifest.MainClass;
            }

            if (!string.IsNullOrWhiteSpace(manifest.Assets))
            {
                resolved.Assets = manifest.Assets;
            }

            if (manifest.AssetIndex is not null)
            {
                resolved.AssetIndex = manifest.AssetIndex;
            }

            if (manifest.JavaVersion?.MajorVersion is > 0)
            {
                effectiveJavaMajor = manifest.JavaVersion.MajorVersion.Value;
            }

            // minecraftArguments: child takes precedence
            if (!string.IsNullOrWhiteSpace(manifest.MinecraftArguments))
            {
                resolved.MinecraftArguments = manifest.MinecraftArguments;
            }

            // arguments: child appends after parent
            if (manifest.Arguments is not null)
            {
                if (manifest.Arguments.Jvm is { Count: > 0 })
                {
                    resolved.HasModernArguments = true;
                    resolved.JvmArguments.AddRange(manifest.Arguments.Jvm);
                }

                if (manifest.Arguments.Game is { Count: > 0 })
                {
                    resolved.HasModernArguments = true;
                    resolved.GameArguments.AddRange(manifest.Arguments.Game);
                }
            }

            // Libraries are accumulated parent -> child so deduplicator gives child priority
            if (manifest.Libraries is { Count: > 0 })
            {
                resolved.Libraries.AddRange(manifest.Libraries);
            }
        }

        if (string.IsNullOrWhiteSpace(resolved.Id))
        {
            resolved.Id = versionName;
        }

        if (effectiveJavaMajor.HasValue)
        {
            resolved.RequiredJavaMajor = effectiveJavaMajor.Value;
            resolved.IsJavaMajorDefaulted = false;
        }
        else
        {
            resolved.RequiredJavaMajor = 8;
            resolved.IsJavaMajorDefaulted = true;
        }

        return resolved;
    }

    private static void LoadChain(
        string minecraftDirectory,
        string versionName,
        List<(string Name, VersionManifestJson Manifest)> chain,
        HashSet<string> visiting)
    {
        if (!visiting.Add(versionName))
        {
            var cyclePath = string.Join(" -> ", chain.Select(x => x.Name).Append(versionName));
            throw new VersionResolutionException($"检测到版本继承循环：{cyclePath}");
        }

        string jsonPath = Path.Combine(minecraftDirectory, "versions", versionName, $"{versionName}.json");
        if (!File.Exists(jsonPath))
        {
            if (chain.Count > 0)
            {
                throw new VersionResolutionException(
                    $"版本“{chain[^1].Name}”继承的父版本“{versionName}”缺失，未找到文件：{jsonPath}");
            }

            throw new VersionResolutionException($"未找到版本配置文件：{jsonPath}");
        }

        VersionManifestJson? manifest;
        try
        {
            string jsonText = File.ReadAllText(jsonPath);
            manifest = JsonSerializer.Deserialize<VersionManifestJson>(jsonText, JsonOptions);
        }
        catch (Exception ex)
        {
            throw new VersionResolutionException($"解析版本 JSON 失败（{jsonPath}）：{ex.Message}", ex);
        }

        if (manifest is null)
        {
            throw new VersionResolutionException($"版本 JSON 为空或格式无效：{jsonPath}");
        }

        chain.Add((versionName, manifest));

        if (!string.IsNullOrWhiteSpace(manifest.InheritsFrom))
        {
            LoadChain(minecraftDirectory, manifest.InheritsFrom.Trim(), chain, visiting);
        }
    }
}
