using System.Diagnostics;
using System.Text.RegularExpressions;
using McOfflineLauncher.Models;

namespace McOfflineLauncher.Services;

public sealed partial class JavaScanner
{
    private static readonly string[] VendorDirectories =
    [
        "Java",
        "Eclipse Adoptium",
        "Zulu",
        "Microsoft"
    ];

    [GeneratedRegex(@"version\s+""([^""]+)""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VersionQuoteRegex();

    [GeneratedRegex(@"openjdk\s+([0-9][0-9._+\-a-zA-Z]*)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OpenJdkRegex();

    public async Task<List<JavaInfo>> ScanAsync(
        string? minecraftDirectory = null,
        IEnumerable<string>? extraPaths = null,
        CancellationToken cancellationToken = default)
    {
        var candidatePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void TryAddJava(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            try
            {
                string full = Path.GetFullPath(path.Trim().Trim('"'));
                string fileName = Path.GetFileName(full);
                if (string.Equals(fileName, "javaw.exe", StringComparison.OrdinalIgnoreCase))
                {
                    string? dir = Path.GetDirectoryName(full);
                    if (!string.IsNullOrEmpty(dir))
                    {
                        string siblingJava = Path.Combine(dir, "java.exe");
                        if (File.Exists(siblingJava))
                        {
                            full = siblingJava;
                        }
                    }
                }

                if (File.Exists(full))
                {
                    candidatePaths.Add(full);
                }
            }
            catch
            {
                // Ignore malformed paths
            }
        }

        // 1. JAVA_HOME
        string? javaHome = Environment.GetEnvironmentVariable("JAVA_HOME");
        if (!string.IsNullOrWhiteSpace(javaHome))
        {
            TryAddJava(Path.Combine(javaHome.Trim().Trim('"'), "bin", "java.exe"));
        }

        // 2. PATH
        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathEnv))
        {
            foreach (string entry in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                string clean = entry.Trim().Trim('"');
                if (!string.IsNullOrEmpty(clean))
                {
                    TryAddJava(Path.Combine(clean, "java.exe"));
                }
            }
        }

        // 3. Program Files & Program Files (x86) vendor folders
        var programRoots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
        }
        .Where(p => !string.IsNullOrWhiteSpace(p))
        .Distinct(StringComparer.OrdinalIgnoreCase);

        foreach (string root in programRoots)
        {
            foreach (string vendor in VendorDirectories)
            {
                string vendorDir = Path.Combine(root, vendor);
                SearchDirectoryForJava(vendorDir, maxDepth: 4, TryAddJava);
            }
        }

        // 4. .minecraft\runtime (selected .minecraft + %APPDATA%\.minecraft)
        if (!string.IsNullOrWhiteSpace(minecraftDirectory))
        {
            SearchDirectoryForJava(Path.Combine(minecraftDirectory, "runtime"), maxDepth: 6, TryAddJava);
        }

        string appDataMcRuntime = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            ".minecraft",
            "runtime");
        SearchDirectoryForJava(appDataMcRuntime, maxDepth: 6, TryAddJava);

        // 5. Extra custom paths
        if (extraPaths is not null)
        {
            foreach (string extra in extraPaths)
            {
                TryAddJava(extra);
            }
        }

        // Probe all discovered candidates in parallel (bounded concurrency)
        using var semaphore = new SemaphoreSlim(6);
        var tasks = candidatePaths.Select(async path =>
        {
            await semaphore.WaitAsync(cancellationToken);
            try
            {
                return await ProbeJavaAsync(path, cancellationToken);
            }
            finally
            {
                semaphore.Release();
            }
        });

        var probed = await Task.WhenAll(tasks);

        return probed
            .Where(j => j is not null)
            .Cast<JavaInfo>()
            .OrderByDescending(j => j.Is64Bit)
            .ThenByDescending(j => j.MajorVersion)
            .ThenBy(j => j.JavaExePath, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<JavaInfo?> ProbeJavaAsync(string path, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        string fullPath = Path.GetFullPath(path);
        string probeExe = fullPath;

        if (string.Equals(Path.GetFileName(fullPath), "javaw.exe", StringComparison.OrdinalIgnoreCase))
        {
            string? dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir))
            {
                string sibling = Path.Combine(dir, "java.exe");
                if (File.Exists(sibling))
                {
                    fullPath = sibling;
                    probeExe = sibling;
                }
            }
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = probeExe,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("-version");

            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return null;
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(4));

            var stdErrTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
            var stdOutTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);

            await proc.WaitForExitAsync(timeoutCts.Token);
            string output = (await stdErrTask) + "\n" + (await stdOutTask);

            return ParseVersionOutput(fullPath, output);
        }
        catch
        {
            return new JavaInfo
            {
                JavaExePath = fullPath,
                VersionString = "未知",
                MajorVersion = 0,
                Architecture = "未知",
                Is64Bit = false
            };
        }
    }

    internal static JavaInfo ParseVersionOutput(string javaExePath, string output)
    {
        string versionStr = "未知";
        var match = VersionQuoteRegex().Match(output);
        if (match.Success)
        {
            versionStr = match.Groups[1].Value.Trim();
        }
        else
        {
            var openJdkMatch = OpenJdkRegex().Match(output);
            if (openJdkMatch.Success)
            {
                versionStr = openJdkMatch.Groups[1].Value.Trim();
            }
        }

        int major = ParseMajorVersion(versionStr);

        bool isArm64 = output.Contains("aarch64", StringComparison.OrdinalIgnoreCase) ||
                       output.Contains("arm64", StringComparison.OrdinalIgnoreCase);
        bool is64Bit = output.Contains("64-Bit", StringComparison.OrdinalIgnoreCase) ||
                       output.Contains("amd64", StringComparison.OrdinalIgnoreCase) ||
                       output.Contains("x86_64", StringComparison.OrdinalIgnoreCase) ||
                       isArm64;

        string arch = isArm64
            ? "ARM64"
            : is64Bit ? "64位" : "32位";

        return new JavaInfo
        {
            JavaExePath = javaExePath,
            VersionString = versionStr,
            MajorVersion = major,
            Architecture = arch,
            Is64Bit = is64Bit && !isArm64
        };
    }

    internal static int ParseMajorVersion(string versionStr)
    {
        if (string.IsNullOrWhiteSpace(versionStr))
        {
            return 0;
        }

        string[] parts = versionStr.Split(['.', '_', '-', '+'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return 0;
        }

        if (int.TryParse(parts[0], out int first))
        {
            if (first == 1 && parts.Length > 1 && int.TryParse(parts[1], out int second))
            {
                return second; // e.g. 1.8.0_512 -> 8
            }

            return first; // e.g. 17.0.21 -> 17, 21.0.13 -> 21, 25.0.5 -> 25
        }

        return 0;
    }

    private static void SearchDirectoryForJava(string rootDir, int maxDepth, Action<string> onFound)
    {
        if (!Directory.Exists(rootDir))
        {
            return;
        }

        var queue = new Queue<(string Dir, int Depth)>();
        queue.Enqueue((rootDir, 0));

        while (queue.Count > 0)
        {
            var (dir, depth) = queue.Dequeue();

            string directJava = Path.Combine(dir, "java.exe");
            if (File.Exists(directJava))
            {
                onFound(directJava);
            }

            if (depth >= maxDepth)
            {
                continue;
            }

            try
            {
                foreach (string subDir in Directory.EnumerateDirectories(dir))
                {
                    queue.Enqueue((subDir, depth + 1));
                }
            }
            catch
            {
                // Skip inaccessible directories
            }
        }
    }
}
