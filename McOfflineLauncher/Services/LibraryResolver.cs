using McOfflineLauncher.Models;

namespace McOfflineLauncher.Services;

public sealed class ResolvedLibrariesResult
{
    public List<string> ClasspathJars { get; } = [];
    public List<NativeLibraryItem> NativeJars { get; } = [];
    public List<string> MissingFiles { get; } = [];
}

public static class LibraryResolver
{
    public sealed record MavenCoordinate(
        string Group,
        string Artifact,
        string Version,
        string? Classifier,
        string Extension)
    {
        public string DedupKey => $"{Group}:{Artifact}:{Classifier ?? string.Empty}";

        public string ToRelativePath()
        {
            string groupPath = Group.Replace('.', '/');
            string fileName = string.IsNullOrEmpty(Classifier)
                ? $"{Artifact}-{Version}.{Extension}"
                : $"{Artifact}-{Version}-{Classifier}.{Extension}";
            return $"{groupPath}/{Artifact}/{Version}/{fileName}";
        }
    }

    public static MavenCoordinate? TryParseMavenCoordinate(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        string trimmed = name.Trim();
        string extension = "jar";
        int atIndex = trimmed.LastIndexOf('@');
        if (atIndex > 0 && atIndex < trimmed.Length - 1)
        {
            extension = trimmed[(atIndex + 1)..];
            trimmed = trimmed[..atIndex];
        }

        string[] parts = trimmed.Split(':');
        if (parts.Length < 3)
        {
            return null;
        }

        string group = parts[0];
        string artifact = parts[1];
        string version = parts[2];
        string? classifier = parts.Length >= 4 && !string.IsNullOrWhiteSpace(parts[3])
            ? parts[3]
            : null;

        return new MavenCoordinate(group, artifact, version, classifier, extension);
    }

    /// <summary>
    /// Resolves libraries accumulated in parent -> child order.
    /// Deduplicates by group:artifact:classifier with child taking priority.
    /// Preserves legacy natives entries even when sharing group:artifact with a regular artifact,
    /// keeps new-style standalone natives-windows jars on the classpath AND in the extraction list,
    /// and excludes arm64 / x86 / non-Windows natives.
    /// </summary>
    public static ResolvedLibrariesResult Resolve(
        IReadOnlyList<LibraryJson> librariesParentToChild,
        string librariesDirectory,
        OsContext? osContext = null)
    {
        osContext ??= OsContext.CurrentWindowsX64();

        // Preserve insertion order while allowing later (child) entries to override earlier (parent) entries
        var orderedKeys = new List<string>();
        var artifactEntries = new Dictionary<string, ResolvedLibrarySlot>(StringComparer.OrdinalIgnoreCase);

        foreach (var lib in librariesParentToChild)
        {
            if (!RuleEvaluator.IsAllowed(lib.Rules, osContext))
            {
                continue;
            }

            var coord = TryParseMavenCoordinate(lib.Name);

            // 1. Handle regular artifact (or new-style standalone natives-windows library)
            bool hasLegacyNativesOnly = lib.Natives is { Count: > 0 } && lib.Downloads?.Artifact is null;
            if (!hasLegacyNativesOnly)
            {
                string? relPath = !string.IsNullOrWhiteSpace(lib.Downloads?.Artifact?.Path)
                    ? lib.Downloads!.Artifact!.Path!
                    : coord?.ToRelativePath();

                if (!string.IsNullOrWhiteSpace(relPath) && !IsDisallowedPlatformArtifact(coord?.Classifier, relPath))
                {
                    string key = coord?.DedupKey ?? $"path:{relPath}";
                    bool isStandaloneWindowsNative = IsWindowsX64NativeClassifier(coord?.Classifier, relPath);

                    Upsert(orderedKeys, artifactEntries, key, new ResolvedLibrarySlot(
                        FullPath: Path.GetFullPath(Path.Combine(librariesDirectory, NormalizeRelativePath(relPath))),
                        AddToClasspath: true,
                        ExtractAsNative: isStandaloneWindowsNative,
                        ExcludePrefixes: lib.Extract?.Exclude ?? []));
                }
            }

            // 2. Handle legacy natives / classifiers mapping (e.g. natives: { "windows": "natives-windows-${arch}" })
            if (lib.Natives is { Count: > 0 } && TryGetWindowsNativeClassifier(lib.Natives, out string nativeClassifier))
            {
                if (!IsDisallowedPlatformArtifact(nativeClassifier, null))
                {
                    string? nativeRelPath = null;
                    if (lib.Downloads?.Classifiers is not null &&
                        lib.Downloads.Classifiers.TryGetValue(nativeClassifier, out var classifierArtifact) &&
                        !string.IsNullOrWhiteSpace(classifierArtifact.Path))
                    {
                        nativeRelPath = classifierArtifact.Path;
                    }
                    else if (coord is not null)
                    {
                        var nativeCoord = coord with { Classifier = nativeClassifier };
                        nativeRelPath = nativeCoord.ToRelativePath();
                    }

                    if (!string.IsNullOrWhiteSpace(nativeRelPath) && !IsDisallowedPlatformArtifact(nativeClassifier, nativeRelPath))
                    {
                        // Use group:artifact:nativeClassifier so it NEVER collides with group:artifact:
                        string nativeKey = coord is not null
                            ? $"{coord.Group}:{coord.Artifact}:{nativeClassifier}"
                            : $"native:{nativeRelPath}";

                        Upsert(orderedKeys, artifactEntries, nativeKey, new ResolvedLibrarySlot(
                            FullPath: Path.GetFullPath(Path.Combine(librariesDirectory, NormalizeRelativePath(nativeRelPath))),
                            AddToClasspath: false,
                            ExtractAsNative: true,
                            ExcludePrefixes: lib.Extract?.Exclude ?? []));
                    }
                }
            }
        }

        var result = new ResolvedLibrariesResult();
        var seenClasspath = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenNative = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenMissing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string key in orderedKeys)
        {
            var slot = artifactEntries[key];

            if (!File.Exists(slot.FullPath))
            {
                if (seenMissing.Add(slot.FullPath))
                {
                    result.MissingFiles.Add(slot.FullPath);
                }
            }

            if (slot.AddToClasspath && seenClasspath.Add(slot.FullPath))
            {
                result.ClasspathJars.Add(slot.FullPath);
            }

            if (slot.ExtractAsNative && seenNative.Add(slot.FullPath))
            {
                result.NativeJars.Add(new NativeLibraryItem
                {
                    JarPath = slot.FullPath,
                    ExcludePrefixes = [.. slot.ExcludePrefixes]
                });
            }
        }

        return result;
    }

    private static void Upsert(
        List<string> orderedKeys,
        Dictionary<string, ResolvedLibrarySlot> map,
        string key,
        ResolvedLibrarySlot slot)
    {
        if (!map.ContainsKey(key))
        {
            orderedKeys.Add(key);
        }
        map[key] = slot;
    }

    private static bool TryGetWindowsNativeClassifier(
        Dictionary<string, string> natives,
        out string resolvedClassifier)
    {
        foreach (var kv in natives)
        {
            if (string.Equals(kv.Key, "windows", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(kv.Value))
            {
                resolvedClassifier = kv.Value.Replace("${arch}", "64", StringComparison.OrdinalIgnoreCase);
                return true;
            }
        }

        resolvedClassifier = string.Empty;
        return false;
    }

    internal static bool IsDisallowedPlatformArtifact(string? classifier, string? relativePath)
    {
        string check = $"{classifier ?? string.Empty} {Path.GetFileName(relativePath ?? string.Empty)}".ToLowerInvariant();

        // Reject arm64 / aarch64 / x86 / 32-bit Windows natives
        if (check.Contains("arm64", StringComparison.Ordinal) ||
            check.Contains("aarch64", StringComparison.Ordinal) ||
            check.Contains("windows-x86", StringComparison.Ordinal) ||
            check.Contains("windows-32", StringComparison.Ordinal) ||
            check.Contains("natives-windows-x86", StringComparison.Ordinal) ||
            check.Contains("natives-windows-32", StringComparison.Ordinal))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(classifier))
        {
            string c = classifier.ToLowerInvariant();
            if (c.Contains("natives-linux", StringComparison.Ordinal) ||
                c.Contains("natives-osx", StringComparison.Ordinal) ||
                c.Contains("natives-macos", StringComparison.Ordinal) ||
                c.EndsWith("-x86", StringComparison.Ordinal) ||
                c.EndsWith("-32", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool IsWindowsX64NativeClassifier(string? classifier, string? relativePath)
    {
        if (IsDisallowedPlatformArtifact(classifier, relativePath))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(classifier))
        {
            string c = classifier.ToLowerInvariant();
            if (c.Contains("natives-windows", StringComparison.Ordinal))
            {
                return true;
            }
        }

        if (!string.IsNullOrWhiteSpace(relativePath))
        {
            string fileName = Path.GetFileName(relativePath).ToLowerInvariant();
            if (fileName.Contains("natives-windows", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string NormalizeRelativePath(string relPath) =>
        relPath.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);

    private sealed record ResolvedLibrarySlot(
        string FullPath,
        bool AddToClasspath,
        bool ExtractAsNative,
        List<string> ExcludePrefixes);
}
