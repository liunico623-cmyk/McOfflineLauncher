using McOfflineLauncher.Services;
using Xunit;

namespace McOfflineLauncher.Tests;

public sealed class PlayerHistoryHelperTests
{
    [Fact]
    public void Record_KeepsAtMost5NamesIncludingCurrent_MostRecentFirst()
    {
        List<string> history = [];
        history = PlayerHistoryHelper.Record(history, "Alice");
        history = PlayerHistoryHelper.Record(history, "Bob");
        history = PlayerHistoryHelper.Record(history, "Charlie");
        history = PlayerHistoryHelper.Record(history, "Dave");
        history = PlayerHistoryHelper.Record(history, "Eve");
        history = PlayerHistoryHelper.Record(history, "Frank");

        Assert.Equal(5, history.Count);
        Assert.Equal(["Frank", "Eve", "Dave", "Charlie", "Bob"], history);
        Assert.DoesNotContain("Alice", history);
    }

    [Fact]
    public void Record_ReenteringExistingName_MovesItToTopWithoutDuplicating()
    {
        var existing = new List<string> { "Steve", "Alex", "Notch", "Herobrine" };
        var updated = PlayerHistoryHelper.Record(existing, "  Notch  ");

        Assert.Equal(4, updated.Count);
        Assert.Equal(["Notch", "Steve", "Alex", "Herobrine"], updated);
    }

    [Fact]
    public void Record_WhitespaceOnly_DoesNotPolluteHistory()
    {
        var existing = new List<string> { "Steve", "Alex" };
        var updated = PlayerHistoryHelper.Record(existing, "   ");

        Assert.Equal(["Steve", "Alex"], updated);
    }
}
