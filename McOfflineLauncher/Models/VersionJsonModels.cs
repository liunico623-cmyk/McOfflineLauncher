using System.Text.Json;
using System.Text.Json.Serialization;

namespace McOfflineLauncher.Models;

public sealed class VersionManifestJson
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("type")]
    public string? Type { get; set; }

    [JsonPropertyName("inheritsFrom")]
    public string? InheritsFrom { get; set; }

    [JsonPropertyName("jar")]
    public string? Jar { get; set; }

    [JsonPropertyName("mainClass")]
    public string? MainClass { get; set; }

    [JsonPropertyName("minecraftArguments")]
    public string? MinecraftArguments { get; set; }

    [JsonPropertyName("arguments")]
    public ArgumentsJson? Arguments { get; set; }

    [JsonPropertyName("assets")]
    public string? Assets { get; set; }

    [JsonPropertyName("assetIndex")]
    public AssetIndexJson? AssetIndex { get; set; }

    [JsonPropertyName("javaVersion")]
    public JavaVersionJson? JavaVersion { get; set; }

    [JsonPropertyName("libraries")]
    public List<LibraryJson>? Libraries { get; set; }
}

public sealed class ArgumentsJson
{
    [JsonPropertyName("game")]
    public List<JsonElement>? Game { get; set; }

    [JsonPropertyName("jvm")]
    public List<JsonElement>? Jvm { get; set; }
}

public sealed class AssetIndexJson
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("sha1")]
    public string? Sha1 { get; set; }

    [JsonPropertyName("size")]
    public long? Size { get; set; }

    [JsonPropertyName("totalSize")]
    public long? TotalSize { get; set; }

    [JsonPropertyName("url")]
    public string? Url { get; set; }
}

public sealed class JavaVersionJson
{
    [JsonPropertyName("component")]
    public string? Component { get; set; }

    [JsonPropertyName("majorVersion")]
    public int? MajorVersion { get; set; }
}

public sealed class LibraryJson
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("url")]
    public string? Url { get; set; }

    [JsonPropertyName("downloads")]
    public LibraryDownloadsJson? Downloads { get; set; }

    [JsonPropertyName("natives")]
    public Dictionary<string, string>? Natives { get; set; }

    [JsonPropertyName("extract")]
    public ExtractRulesJson? Extract { get; set; }

    [JsonPropertyName("rules")]
    public List<RuleJson>? Rules { get; set; }
}

public sealed class LibraryDownloadsJson
{
    [JsonPropertyName("artifact")]
    public ArtifactJson? Artifact { get; set; }

    [JsonPropertyName("classifiers")]
    public Dictionary<string, ArtifactJson>? Classifiers { get; set; }
}

public sealed class ArtifactJson
{
    [JsonPropertyName("path")]
    public string? Path { get; set; }

    [JsonPropertyName("sha1")]
    public string? Sha1 { get; set; }

    [JsonPropertyName("size")]
    public long? Size { get; set; }

    [JsonPropertyName("url")]
    public string? Url { get; set; }
}

public sealed class ExtractRulesJson
{
    [JsonPropertyName("exclude")]
    public List<string>? Exclude { get; set; }
}

public sealed class RuleJson
{
    [JsonPropertyName("action")]
    public string? Action { get; set; }

    [JsonPropertyName("os")]
    public OsRuleJson? Os { get; set; }

    [JsonPropertyName("features")]
    public Dictionary<string, JsonElement>? Features { get; set; }
}

public sealed class OsRuleJson
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("arch")]
    public string? Arch { get; set; }

    [JsonPropertyName("version")]
    public string? Version { get; set; }

    [JsonPropertyName("versionRange")]
    public OsVersionRangeJson? VersionRange { get; set; }
}

public sealed class OsVersionRangeJson
{
    [JsonPropertyName("min")]
    public string? Min { get; set; }

    [JsonPropertyName("max")]
    public string? Max { get; set; }
}

public sealed class ResolvedVersion
{
    public string VersionName { get; set; } = string.Empty;
    public string Id { get; set; } = string.Empty;
    public string Type { get; set; } = "release";
    public string? JarField { get; set; }
    public string MainClass { get; set; } = string.Empty;
    public string? MinecraftArguments { get; set; }
    public List<JsonElement> JvmArguments { get; set; } = [];
    public List<JsonElement> GameArguments { get; set; } = [];
    public bool HasModernArguments { get; set; }
    public string? Assets { get; set; }
    public AssetIndexJson? AssetIndex { get; set; }
    public int RequiredJavaMajor { get; set; } = 8;
    public bool IsJavaMajorDefaulted { get; set; } = true;
    public List<LibraryJson> Libraries { get; set; } = [];

    /// <summary>
    /// Inheritance chain from child to root parent, e.g. ["1.20.4-fabric", "1.20.4"].
    /// </summary>
    public List<string> InheritanceChain { get; set; } = [];
}
