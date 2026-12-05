using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using McOfflineLauncher.Models;

namespace McOfflineLauncher.Services;

public sealed record OsContext(string Name, string Arch, string Version)
{
    public static OsContext CurrentWindowsX64()
    {
        var ver = Environment.OSVersion.Version;
        string versionStr = $"{ver.Major}.{ver.Minor}.{ver.Build}";
        string arch = RuntimeInformation.OSArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.X86 => "x86",
            Architecture.Arm64 => "arm64",
            _ => "x64"
        };
        return new OsContext("windows", arch, versionStr);
    }
}

public static class RuleEvaluator
{
    /// <summary>
    /// Evaluates Mojang rules array:
    /// - If rules is null or empty: allowed (true).
    /// - If rules has entries: default disallowed (false), evaluated in order, last matching rule wins.
    /// - Any rule containing non-empty features is treated as non-matching.
    /// </summary>
    public static bool IsAllowed(IReadOnlyList<RuleJson>? rules, OsContext? osContext = null)
    {
        if (rules is null || rules.Count == 0)
        {
            return true;
        }

        osContext ??= OsContext.CurrentWindowsX64();
        bool allowed = false;

        foreach (var rule in rules)
        {
            if (!DoesRuleMatch(rule, osContext))
            {
                continue;
            }

            if (string.Equals(rule.Action, "allow", StringComparison.OrdinalIgnoreCase))
            {
                allowed = true;
            }
            else if (string.Equals(rule.Action, "disallow", StringComparison.OrdinalIgnoreCase))
            {
                allowed = false;
            }
        }

        return allowed;
    }

    private static bool DoesRuleMatch(RuleJson rule, OsContext osContext)
    {
        // Rules with features never match in this offline launcher
        if (rule.Features is { Count: > 0 })
        {
            return false;
        }

        if (rule.Os is null)
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(rule.Os.Name))
        {
            if (!string.Equals(rule.Os.Name, osContext.Name, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        if (!string.IsNullOrWhiteSpace(rule.Os.Arch))
        {
            if (!MatchesArch(rule.Os.Arch, osContext.Arch))
            {
                return false;
            }
        }

        if (!string.IsNullOrWhiteSpace(rule.Os.Version))
        {
            try
            {
                if (!Regex.IsMatch(osContext.Version, rule.Os.Version, RegexOptions.CultureInvariant))
                {
                    return false;
                }
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        if (rule.Os.VersionRange is not null)
        {
            if (!MatchesVersionRange(osContext.Version, rule.Os.VersionRange))
            {
                return false;
            }
        }

        return true;
    }

    private static bool MatchesArch(string ruleArch, string currentArch)
    {
        static string Normalize(string arch) => arch.Trim().ToLowerInvariant() switch
        {
            "amd64" or "x86_64" or "x64" => "x64",
            "x86" or "i386" or "i686" => "x86",
            "arm64" or "aarch64" => "arm64",
            var other => other
        };

        return Normalize(ruleArch) == Normalize(currentArch);
    }

    private static bool MatchesVersionRange(string currentVersion, OsVersionRangeJson range)
    {
        if (!TryParseVersion(currentVersion, out var cur))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(range.Min) && TryParseVersion(range.Min, out var minVer))
        {
            if (cur < minVer)
            {
                return false;
            }
        }

        if (!string.IsNullOrWhiteSpace(range.Max) && TryParseVersion(range.Max, out var maxVer))
        {
            if (cur > maxVer)
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryParseVersion(string input, out Version version)
    {
        var normalized = input.Trim();
        if (!normalized.Contains('.'))
        {
            normalized += ".0";
        }
        return Version.TryParse(normalized, out version!);
    }
}
