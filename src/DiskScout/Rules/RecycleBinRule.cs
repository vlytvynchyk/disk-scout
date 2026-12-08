namespace DiskScout.Rules;

public class RecycleBinRule : ISpaceWasterRule
{
    /// <summary>Emptying it ends the chance to restore what is in it.</summary>
    public WasterKind Kind => WasterKind.Review;

    public string Category => "Recycle Bin";

    public bool Matches(TreeNode node) =>
        node.Name.Equals("$Recycle.Bin", StringComparison.OrdinalIgnoreCase) ||
        node.Name.Equals(".Trash", StringComparison.Ordinal) ||
        node.Name.Equals(".Trash-1000", StringComparison.Ordinal);

    public string GetDescription(TreeNode node) => "Deleted files in Recycle Bin / Trash";

    public CleanupSuggestion CreateSuggestion(long totalSize) => new(
        Category,
        OperatingSystem.IsWindows() ? "Empty the Recycle Bin" : "Empty the Trash",
        totalSize,
        OperatingSystem.IsWindows()
            ? "Run in PowerShell as Administrator: Clear-RecycleBin -Force"
            : "Run in terminal: rm -rf ~/.local/share/Trash/*");
}
