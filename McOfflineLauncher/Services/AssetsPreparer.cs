using System.Text.Json;
using McOfflineLauncher.Models;

namespace McOfflineLauncher.Services;

public sealed class AssetsPrepareResult
{
    public string AssetIndexId { get; set; } = "legacy";
    public string AssetIndexPath { get; set; } = string.Empty;
    public string AssetsRoot { get; set; } = string.Empty;
    public string GameAssetsDirectory { get; set; } = string.Empty;
    public bool AssetIndexMissing { get; set; }
    public List<string> Warnings { get; } = [];
}

public static class AssetsPreparer
{
    public static AssetsPrepareResult Prepare(
        ResolvedVersion resolved,
        string minecraftDirectory,
        string gameDirectory,
        bool materializeLegacyFiles = true)
    {
        string assetsRoot = Path.GetFullPath(Path.Combine(minecraftDirectory, "assets"));
        string assetIndexId = !string.IsNullOrWhiteSpace(resolved.AssetIndex?.Id)
            ? resolved.AssetIndex!.Id!
            : !string.IsNullOrWhiteSpace(resolved.Assets)
                ? resolved.Assets!
                : "legacy";

        string assetIndexPath = Path.Combine(assetsRoot, "indexes", $"{assetIndexId}.json");

        var result = new AssetsPrepareResult
        {
            AssetIndexId = assetIndexId,
            AssetIndexPath = assetIndexPath,
            AssetsRoot = assetsRoot,
            GameAssetsDirectory = Path.Combine(assetsRoot, "virtual", assetIndexId)
        };

        if (!File.Exists(assetIndexPath))
        {
            result.AssetIndexMissing = true;
            return result;
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(assetIndexPath));
            var root = doc.RootElement;

            bool isVirtual = root.TryGetProperty("virtual", out var vProp) &&
                             vProp.ValueKind == JsonValueKind.True;
            bool mapToResources = root.TryGetProperty("map_to_resources", out var mProp) &&
                                  mProp.ValueKind == JsonValueKind.True;

            if (mapToResources)
            {
                result.GameAssetsDirectory = Path.GetFullPath(Path.Combine(gameDirectory, "resources"));
            }
            else if (isVirtual)
            {
                result.GameAssetsDirectory = Path.GetFullPath(Path.Combine(assetsRoot, "virtual", assetIndexId));
            }
            else
            {
                result.GameAssetsDirectory = Path.GetFullPath(Path.Combine(assetsRoot, "virtual", "legacy"));
            }

            if ((isVirtual || mapToResources) &&
                materializeLegacyFiles &&
                root.TryGetProperty("objects", out var objectsElem) &&
                objectsElem.ValueKind == JsonValueKind.Object)
            {
                MaterializeObjects(objectsElem, assetsRoot, result.GameAssetsDirectory, result.Warnings);
            }
        }
        catch (Exception ex)
        {
            result.Warnings.Add($"读取资源索引文件失败（{assetIndexPath}）：{ex.Message}");
        }

        return result;
    }

    private static void MaterializeObjects(
        JsonElement objectsElem,
        string assetsRoot,
        string targetRoot,
        List<string> warnings)
    {
        Directory.CreateDirectory(targetRoot);
        string fullTargetRoot = Path.GetFullPath(targetRoot);
        string fullTargetRootWithSep = fullTargetRoot.EndsWith(Path.DirectorySeparatorChar)
            ? fullTargetRoot
            : fullTargetRoot + Path.DirectorySeparatorChar;

        string objectsDir = Path.Combine(assetsRoot, "objects");

        foreach (var prop in objectsElem.EnumerateObject())
        {
            string relPath = prop.Name.Replace('\\', '/');
            if (!NativesExtractor.IsSafeZipEntryPath(relPath, fullTargetRoot, fullTargetRootWithSep))
            {
                warnings.Add($"跳过不安全的资源路径：{prop.Name}");
                continue;
            }

            if (!prop.Value.TryGetProperty("hash", out var hashProp) ||
                hashProp.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            string? hash = hashProp.GetString();
            if (string.IsNullOrWhiteSpace(hash) || hash.Length < 2)
            {
                continue;
            }

            string srcFile = Path.Combine(objectsDir, hash[..2], hash);
            if (!File.Exists(srcFile))
            {
                continue;
            }

            string dstFile = Path.GetFullPath(Path.Combine(fullTargetRoot, relPath.Replace('/', Path.DirectorySeparatorChar)));
            if (!dstFile.StartsWith(fullTargetRootWithSep, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                if (File.Exists(dstFile) && new FileInfo(dstFile).Length == new FileInfo(srcFile).Length)
                {
                    continue;
                }

                string? dstDir = Path.GetDirectoryName(dstFile);
                if (!string.IsNullOrEmpty(dstDir))
                {
                    Directory.CreateDirectory(dstDir);
                }

                File.Copy(srcFile, dstFile, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                warnings.Add($"复制旧版虚拟资源失败：{dstFile} ({ex.Message})");
            }
        }
    }
}
