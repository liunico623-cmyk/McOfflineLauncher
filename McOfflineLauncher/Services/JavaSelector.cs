using McOfflineLauncher.Models;

namespace McOfflineLauncher.Services;

public static class JavaSelector
{
    /// <summary>
    /// Selects the best matching Java runtime for the target Minecraft version's required Java major version.
    /// Priority:
    /// 1. 64-bit exact major version match (preferring JDK bin over nested jre\bin)
    /// 2. 64-bit closest higher major version (if exact match is unavailable)
    /// 3. 64-bit highest available major version
    /// 4. Any available Java (exact major first, then highest major)
    /// </summary>
    public static JavaInfo? SelectBest(IReadOnlyList<JavaInfo> availableJavas, int requiredMajorVersion)
    {
        if (availableJavas.Count == 0)
        {
            return null;
        }

        int targetMajor = requiredMajorVersion > 0 ? requiredMajorVersion : 8;

        static int PathRank(JavaInfo j)
        {
            string p = j.JavaExePath ?? string.Empty;
            // Prefer primary JDK bin\java.exe over nested jre\bin\java.exe
            return p.Contains(@"\jre\bin\", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        }

        var x64Javas = availableJavas.Where(j => j.Is64Bit).ToList();
        if (x64Javas.Count > 0)
        {
            // 1. Exact major match
            var exact = x64Javas
                .Where(j => j.MajorVersion == targetMajor)
                .OrderBy(PathRank)
                .ThenByDescending(j => j.VersionString, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
            if (exact is not null)
            {
                return exact;
            }

            // 2. Closest higher major version
            var closestHigher = x64Javas
                .Where(j => j.MajorVersion > targetMajor)
                .OrderBy(j => j.MajorVersion)
                .ThenBy(PathRank)
                .ThenByDescending(j => j.VersionString, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
            if (closestHigher is not null)
            {
                return closestHigher;
            }

            // 3. Highest available 64-bit Java
            return x64Javas
                .OrderByDescending(j => j.MajorVersion)
                .ThenBy(PathRank)
                .ThenByDescending(j => j.VersionString, StringComparer.OrdinalIgnoreCase)
                .First();
        }

        // 4. Fallback when no 64-bit Java is present
        return availableJavas
            .OrderByDescending(j => j.MajorVersion == targetMajor)
            .ThenByDescending(j => j.MajorVersion)
            .ThenBy(PathRank)
            .First();
    }
}
