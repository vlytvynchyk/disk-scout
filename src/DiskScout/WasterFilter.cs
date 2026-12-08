using System.Globalization;

namespace DiskScout;

/// <summary>
/// Which space wasters a report keeps. <see cref="SpaceAnalyzer"/> applies it, so the suggestions
/// add up only what is kept. A waster left out still hides what is inside it: a recent
/// node_modules doesn't turn into a list of its packages.
/// </summary>
/// <param name="NotWrittenSince">Keep only locations with no write since this time (UTC), from --older-than.</param>
public sealed record WasterFilter(DateTime? NotWrittenSince = null)
{
    public bool IsEmpty => NotWrittenSince == null;

    public bool Includes(TreeNode node) =>
        NotWrittenSince is not DateTime cutoff
        || node.NewestWrite is not DateTime written
        || written < cutoff;
}

public static class AgeParser
{
    /// <summary>
    /// Turns an age such as 90d, 12w, 6m or 1y (days, weeks, months, years) into the time that
    /// long before <paramref name="nowUtc"/>.
    /// </summary>
    public static bool TryParseCutoff(string? text, DateTime nowUtc, out DateTime cutoffUtc)
    {
        cutoffUtc = default;
        if (string.IsNullOrWhiteSpace(text)) return false;

        text = text.Trim();
        var unit = char.ToLowerInvariant(text[^1]);
        if (!int.TryParse(text.AsSpan(0, text.Length - 1), NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n <= 0)
            return false;

        try
        {
            cutoffUtc = unit switch
            {
                'd' => nowUtc.AddDays(-n),
                'w' => nowUtc.AddDays(-7.0 * n),
                'm' => nowUtc.AddMonths(-n),
                'y' => nowUtc.AddYears(-n),
                _ => throw new FormatException(),
            };
            return true;
        }
        catch (Exception e) when (e is FormatException or ArgumentOutOfRangeException)
        {
            return false;
        }
    }
}
