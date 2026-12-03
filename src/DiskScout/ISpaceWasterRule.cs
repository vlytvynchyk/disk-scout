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

public interface ISpaceWasterRule
{
    string Category { get; }

    /// <summary>Which nodes are offered to <see cref="Matches"/>: directories unless a rule says otherwise.</summary>
    RuleTarget Target => RuleTarget.Directory;

    bool Matches(TreeNode node);
    string GetDescription(TreeNode node);
    CleanupSuggestion CreateSuggestion(long totalSize);
}
