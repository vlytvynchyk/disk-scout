using System.Globalization;

namespace DiskScout;

/// <summary>
/// Which space wasters a report keeps. <see cref="SpaceAnalyzer"/> applies it, so the suggestions
/// add up only what is kept. A waster left out still hides what is inside it: a recent
/// node_modules doesn't turn into a list of its packages.
/// </summary>
/// <param name="NotWrittenSince">Keep only locations with no write since this time (UTC), from --older-than.</param>
/// <param name="Categories">Keep only these rules, by id (nuget-packages) or category name (NuGet Packages), from --category.</param>
public sealed record WasterFilter(DateTime? NotWrittenSince = null, IReadOnlyCollection<string>? Categories = null)
{
    public bool IsEmpty => NotWrittenSince == null && Categories is not { Count: > 0 };

    /// <param name="newestWrite">The location's newest write: <see cref="TreeNode.NewestWrite"/>, less what the rule carves out.</param>
    public bool Includes(ISpaceWasterRule rule, DateTime? newestWrite) =>
        IncludesRule(rule)
        && (NotWrittenSince is not DateTime cutoff
            || newestWrite is not DateTime written
            || written < cutoff);

    public bool IncludesRule(ISpaceWasterRule rule) =>
        Categories is not { Count: > 0 } categories
        || categories.Any(c => Names(c, rule));

    /// <summary>The names in <paramref name="categories"/> that match none of <paramref name="rules"/>.</summary>
    public static List<string> Unknown(IEnumerable<string> categories, IEnumerable<ISpaceWasterRule> rules) =>
        categories.Where(c => !rules.Any(r => Names(c, r))).ToList();

    private static bool Names(string name, ISpaceWasterRule rule) =>
        name.Equals(rule.Id, StringComparison.OrdinalIgnoreCase)
        || name.Equals(rule.Category, StringComparison.OrdinalIgnoreCase);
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
