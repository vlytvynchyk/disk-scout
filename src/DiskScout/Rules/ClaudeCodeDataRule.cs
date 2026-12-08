namespace DiskScout.Rules;

/// <summary>
/// Claude Code keeps its working data in Temp/claude. Temp carves it out, so the Temp command
/// leaves it alone; this rule shows its size for context.
/// </summary>
public class ClaudeCodeDataRule : ISpaceWasterRule
{
    /// <summary>It holds session history: deleting it loses past sessions.</summary>
    public WasterKind Kind => WasterKind.Info;

    public string Category => "Claude Code Data";

    public bool Matches(TreeNode node) =>
        node.Name.Equals("claude", StringComparison.OrdinalIgnoreCase) && TempFilesRule.IsTempFolder(node.Parent);

    public string GetDescription(TreeNode node) => "Claude Code session data";

    public CleanupSuggestion CreateSuggestion(long totalSize) => new(
        Category,
        "Leave Claude Code's data in Temp alone: it holds session history, and deleting it loses past sessions",
        totalSize,
        "");
}
