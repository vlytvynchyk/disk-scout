using DiskScout.Insights;

namespace DiskScout.Rules;

/// <summary>
/// A repository folder with the same origin as a newer clone elsewhere in the scan. The newest clone
/// is not reported. The whole folder is the match, so what is inside it (.git, node_modules, bin)
/// is not reported again. Clones under 50 MB are left to the other rules: not worth a line.
/// </summary>
public class DuplicateCloneRule(RepoInsights repos) : ISpaceWasterRule
{
    /// <summary>A clone can hold uncommitted, stashed or unpushed work.</summary>
    public WasterKind Kind => WasterKind.Review;

    private const long MinimumCloneSize = 50 * 1024 * 1024;

    public string Category => "Duplicate Clones";

    public bool Matches(TreeNode node) =>
        node.TotalSize >= MinimumCloneSize && repos.Duplicates.ContainsKey(node.FullPath);

    public string GetDescription(TreeNode node) =>
        repos.Duplicates.TryGetValue(node.FullPath, out var clone)
            ? $"Clone of {clone.Origin}; the most recently changed clone is {clone.NewestClone}"
            : "Clone of a repository cloned elsewhere too";

    public CleanupSuggestion CreateSuggestion(long totalSize) => new(
        Category,
        "Delete clones you no longer need, once they hold no uncommitted, stashed or unpushed work",
        totalSize,
        (OperatingSystem.IsWindows() ? "Run in PowerShell: " : "Run in terminal: ") +
        "git -C <clone> status --porcelain; git -C <clone> stash list; git -C <clone> log --branches --not --remotes --oneline\n" +
        "         If all three print nothing: " +
        (OperatingSystem.IsWindows() ? "Remove-Item -Recurse -Force <clone>" : "rm -rf <clone>"));
}

/// <summary>
/// .git/worktrees entries whose worktree folder was deleted without git worktree remove. They take
/// little space, but keep their branch checked out, so it can't be checked out anywhere else.
/// </summary>
public class StaleWorktreeRule(RepoInsights repos) : ISpaceWasterRule
{
    public WasterKind Kind => WasterKind.Info;

    public string Category => "Stale Worktree Entries";

    /// <summary>Listed whatever their size: the point is the branch they hold, not the space.</summary>
    public long MinimumSuggestionSize => 0;

    public bool Matches(TreeNode node) => repos.StaleWorktrees.Contains(node.FullPath);

    public string GetDescription(TreeNode node) => "Worktree entry whose folder is gone";

    public CleanupSuggestion CreateSuggestion(long totalSize) => new(
        Category,
        "Prune worktree entries whose folders are gone (until then their branches stay checked out)",
        totalSize,
        (OperatingSystem.IsWindows() ? "Run in PowerShell (inside repo): " : "Run in terminal (inside repo): ") +
        "git worktree prune -v");
}
