namespace DiskScout.Rules;

public class WindowsUpgradeRule : ISpaceWasterRule
{
    /// <summary>Removing it ends the option to go back to the previous Windows version.</summary>
    public WasterKind Kind => WasterKind.Review;

    public string Category => "Windows Upgrade Leftovers";

    public bool Matches(TreeNode node) =>
        IsPreviousInstallation(node) ||
        node.Name.Equals("$Windows.~BT", StringComparison.OrdinalIgnoreCase) ||
        node.Name.Equals("$Windows.~WS", StringComparison.OrdinalIgnoreCase);

    public string GetDescription(TreeNode node) =>
        IsPreviousInstallation(node) ? "Previous Windows installation" : "Windows upgrade files";

    public CleanupSuggestion CreateSuggestion(long totalSize) => new(
        Category,
        "Remove the previous Windows installation and upgrade files (you can no longer roll back the last upgrade)",
        totalSize,
        "Open Settings > System > Storage > Temporary files and select \"Previous Windows installation(s)\"\n" +
        "         or run as Administrator: cleanmgr /d C:  then \"Clean up system files\"");

    private static bool IsPreviousInstallation(TreeNode node) =>
        node.Name.Equals("Windows.old", StringComparison.OrdinalIgnoreCase);
}
