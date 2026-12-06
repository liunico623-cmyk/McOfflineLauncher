namespace McOfflineLauncher.Models;

public enum ContentCategory
{
    Mods,
    ResourcePacks,
    ShaderPacks
}

public sealed class ContentItem
{
    public ContentCategory Category { get; set; }
    public string FullPath { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
    public bool CanToggle { get; set; } = true;
    public bool IsDirectory { get; set; }
    public long SizeBytes { get; set; }

    public string SizeText
    {
        get
        {
            if (IsDirectory)
            {
                return "文件夹";
            }

            if (SizeBytes >= 1024L * 1024L)
            {
                return $"{SizeBytes / (1024.0 * 1024.0):F2} MB";
            }

            if (SizeBytes >= 1024L)
            {
                return $"{SizeBytes / 1024.0:F1} KB";
            }

            return $"{SizeBytes} B";
        }
    }

    public string Subtitle
    {
        get
        {
            var parts = new List<string> { FileName, SizeText };
            if (!string.IsNullOrWhiteSpace(Description))
            {
                parts.Add(Description);
            }
            return string.Join(" · ", parts);
        }
    }

    public string VersionBadge => string.IsNullOrWhiteSpace(Version) ? string.Empty : $"v{Version.TrimStart('v', 'V')}";

    public string ToggleTooltip => CanToggle
        ? (IsEnabled ? "点击禁用（重命名为 .disabled）" : "点击启用（移除 .disabled 后缀）")
        : "文件夹格式不支持 .disabled 禁用，请手动移出或删除";
}
