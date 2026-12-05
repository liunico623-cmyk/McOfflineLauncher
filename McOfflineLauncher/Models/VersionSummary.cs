namespace McOfflineLauncher.Models;

public sealed class VersionSummary
{
    public string Name { get; set; } = string.Empty;
    public string Id { get; set; } = string.Empty;
    public string Type { get; set; } = "release";
    public string JsonPath { get; set; } = string.Empty;
    public string? InheritsFrom { get; set; }
    public int RequiredJavaMajor { get; set; } = 8;
    public bool IsJavaMajorDefaulted { get; set; }
    public string? ParseWarning { get; set; }

    public string DisplayName =>
        string.IsNullOrEmpty(ParseWarning)
            ? $"{Name}  (Java {RequiredJavaMajor}+)"
            : $"{Name}  [配置异常]";

    public override string ToString() => DisplayName;
}
