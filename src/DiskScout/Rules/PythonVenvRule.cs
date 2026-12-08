namespace DiskScout.Rules;

public class PythonVenvRule : ISpaceWasterRule
{
    /// <summary>A venv can be rebuilt, but only from its project's requirements, and some are in use.</summary>
    public WasterKind Kind => WasterKind.Review;

    public string Category => "Python Virtual Envs";

    public bool Matches(TreeNode node) =>
        node.Name.Equals(".tox", StringComparison.OrdinalIgnoreCase) ||
        node.Name.Equals(".venv", StringComparison.OrdinalIgnoreCase) ||
        node.Name.Equals("venv", StringComparison.OrdinalIgnoreCase);

    public string GetDescription(TreeNode node) => "Python virtual environment";

    public CleanupSuggestion CreateSuggestion(long totalSize) => new(
        Category,
        "Remove unused virtual environments",
        totalSize,
        OperatingSystem.IsWindows()
            ? "Run in PowerShell: Remove-Item -Recurse <path>\\.venv"
            : "Run in terminal: rm -rf <path>/.venv");
}
