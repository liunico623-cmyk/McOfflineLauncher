namespace McOfflineLauncher.Services;

public static class PlayerHistoryHelper
{
    public const int DefaultMaxCount = 5;

    /// <summary>
    /// Normalizes a recent player name list, keeping at most <paramref name="maxCount"/> unique non-empty names.
    /// </summary>
    public static List<string> Normalize(IEnumerable<string>? existing, string? currentName = null, int maxCount = DefaultMaxCount)
    {
        int limit = Math.Max(1, maxCount);
        var result = new List<string>(limit);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void TryAdd(string? raw)
        {
            if (result.Count >= limit || string.IsNullOrWhiteSpace(raw))
            {
                return;
            }

            string trimmed = raw.Trim();
            if (seen.Add(trimmed))
            {
                result.Add(trimmed);
            }
        }

        TryAdd(currentName);

        if (existing is not null)
        {
            foreach (string name in existing)
            {
                TryAdd(name);
            }
        }

        return result;
    }

    /// <summary>
    /// Records <paramref name="playerName"/> as the most recent entry (index 0),
    /// deduplicates, and caps the total list size to <paramref name="maxCount"/> (including the current name).
    /// </summary>
    public static List<string> Record(IEnumerable<string>? existing, string? playerName, int maxCount = DefaultMaxCount)
    {
        return Normalize(existing, playerName, maxCount);
    }
}
