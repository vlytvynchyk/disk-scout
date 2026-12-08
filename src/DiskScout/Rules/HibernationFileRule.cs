namespace DiskScout.Rules;

public class HibernationFileRule : ISpaceWasterRule
{
    /// <summary>Removing it turns off hibernation and Fast Startup.</summary>
    public WasterKind Kind => WasterKind.Review;

    public string Category => "Hibernation File";

    public RuleTarget Target => RuleTarget.File;

    public bool Matches(TreeNode node) =>
        node.Name.Equals("hiberfil.sys", StringComparison.OrdinalIgnoreCase);

    public string GetDescription(TreeNode node) => "Windows hibernation file";

    public CleanupSuggestion CreateSuggestion(long totalSize) => new(
        Category,
        "Turn off hibernation if you don't use it (this also turns off Fast Startup)",
        totalSize,
        "Run in PowerShell as Administrator: powercfg /h off\n" +
        "         To keep Fast Startup with a smaller file instead: powercfg /h /type reduced");
}
