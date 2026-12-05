using System.Text.Json;
using McOfflineLauncher.Models;
using McOfflineLauncher.Services;
using Xunit;

namespace McOfflineLauncher.Tests;

public sealed class RuleEvaluatorTests
{
    private static readonly OsContext Win10X64 = new("windows", "x64", "10.0.26100");

    [Fact]
    public void EmptyOrNullRules_IsAllowed()
    {
        Assert.True(RuleEvaluator.IsAllowed(null, Win10X64));
        Assert.True(RuleEvaluator.IsAllowed([], Win10X64));
    }

    [Fact]
    public void NonEmptyRules_DefaultDisallowed_WhenNothingMatches()
    {
        var rules = new List<RuleJson>
        {
            new() { Action = "allow", Os = new OsRuleJson { Name = "osx" } }
        };

        Assert.False(RuleEvaluator.IsAllowed(rules, Win10X64));
    }

    [Fact]
    public void SequentialRules_LastMatchWins()
    {
        var allowThenDisallowWin = new List<RuleJson>
        {
            new() { Action = "allow" },
            new() { Action = "disallow", Os = new OsRuleJson { Name = "windows" } }
        };
        Assert.False(RuleEvaluator.IsAllowed(allowThenDisallowWin, Win10X64));

        var allowThenDisallowOsx = new List<RuleJson>
        {
            new() { Action = "allow" },
            new() { Action = "disallow", Os = new OsRuleJson { Name = "osx" } }
        };
        Assert.True(RuleEvaluator.IsAllowed(allowThenDisallowOsx, Win10X64));
    }

    [Fact]
    public void OsArchAndVersionRegex_MatchProperly()
    {
        var x64Win10 = new List<RuleJson>
        {
            new()
            {
                Action = "allow",
                Os = new OsRuleJson { Name = "windows", Arch = "amd64", Version = @"^10\." }
            }
        };
        Assert.True(RuleEvaluator.IsAllowed(x64Win10, Win10X64));

        var x86Rule = new List<RuleJson>
        {
            new()
            {
                Action = "allow",
                Os = new OsRuleJson { Name = "windows", Arch = "x86" }
            }
        };
        Assert.False(RuleEvaluator.IsAllowed(x86Rule, Win10X64));
    }

    [Fact]
    public void FeaturesRule_AlwaysTreatedAsNonMatching()
    {
        using var doc = JsonDocument.Parse("""{"is_demo_user": true}""");
        var features = new Dictionary<string, JsonElement>
        {
            ["is_demo_user"] = doc.RootElement.GetProperty("is_demo_user").Clone()
        };

        var rules = new List<RuleJson>
        {
            new() { Action = "allow", Features = features }
        };

        Assert.False(RuleEvaluator.IsAllowed(rules, Win10X64));
    }
}
