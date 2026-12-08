namespace DiskScout;

/// <summary>Which kinds of tree nodes the analyzer offers to a rule.</summary>
[Flags]
public enum RuleTarget
{
    Directory = 1,

    /// <summary>
    /// Individual files. The scanner keeps only large files (100 MB and up) as tree nodes,
    /// so file rules never see small files.
    /// </summary>
    File = 2,
}

/// <summary>What deleting a waster's files would mean, so that adding up sizes means something.</summary>
public enum WasterKind
{
    /// <summary>Safe to delete: it downloads or rebuilds on demand.</summary>
    Reclaimable,

    /// <summary>Frees space, but loses something that may matter: decide location by location.</summary>
    Review,

    /// <summary>Shown for context; deleting it is not how to get the space back.</summary>
    Info,
}

public interface ISpaceWasterRule
{
    string Category { get; }

    /// <summary>A stable identifier for scripts and filters: the category in lower case with dashes.</summary>
    string Id => RuleIds.FromCategory(Category);

    WasterKind Kind => WasterKind.Reclaimable;

    /// <summary>Which nodes are offered to <see cref="Matches"/>: directories unless a rule says otherwise.</summary>
    RuleTarget Target => RuleTarget.Directory;

    bool Matches(TreeNode node);

    /// <summary>
    /// A child of a matched folder that is not part of the match: it is left out of the waster's
    /// size and checked on its own (Temp holds folders that apps keep there on purpose).
    /// </summary>
    bool IsCarvedOut(TreeNode child) => false;

    /// <summary>
    /// Steps that move these locations under <paramref name="target"/> (--move-to) instead of
    /// deleting them, built with <see cref="Rules.Relocation"/>; null when moving isn't the answer.
    /// </summary>
    string? RelocationHint(string target, IReadOnlyList<string> paths) => null;

    /// <summary>The category gets a cleanup suggestion once its total reaches this size.</summary>
    long MinimumSuggestionSize => 50 * 1024 * 1024;

    string GetDescription(TreeNode node);
    CleanupSuggestion CreateSuggestion(long totalSize);
}

public static class RuleIds
{
    /// <summary>"NuGet Cache" → "nuget-cache", ".NET Build Output" → "dotnet-build-output".</summary>
    public static string FromCategory(string category)
    {
        var text = category.Replace(".NET", "dotnet", StringComparison.OrdinalIgnoreCase);
        var chars = new System.Text.StringBuilder(text.Length);
        foreach (var c in text.ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(c))
                chars.Append(c);
            else if (chars.Length > 0 && chars[^1] != '-')
                chars.Append('-');
        }
        return chars.ToString().TrimEnd('-');
    }
}
