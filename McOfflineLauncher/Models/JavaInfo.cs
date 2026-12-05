namespace McOfflineLauncher.Models;

public sealed class JavaInfo
{
    public string JavaExePath { get; set; } = string.Empty;
    public string VersionString { get; set; } = "未知";
    public int MajorVersion { get; set; }
    public string Architecture { get; set; } = "未知";
    public bool Is64Bit { get; set; }

    public string GetExecutablePath(bool useJavaw)
    {
        if (string.IsNullOrWhiteSpace(JavaExePath))
        {
            return string.Empty;
        }

        if (!useJavaw)
        {
            return JavaExePath;
        }

        var dir = Path.GetDirectoryName(JavaExePath);
        if (string.IsNullOrEmpty(dir))
        {
            return JavaExePath;
        }

        var javaw = Path.Combine(dir, "javaw.exe");
        return File.Exists(javaw) ? javaw : JavaExePath;
    }

    public string DisplayName =>
        MajorVersion > 0
            ? $"Java {MajorVersion} ({VersionString}) [{Architecture}] - {JavaExePath}"
            : $"Java ({VersionString}) [{Architecture}] - {JavaExePath}";

    public override string ToString() => DisplayName;
}
