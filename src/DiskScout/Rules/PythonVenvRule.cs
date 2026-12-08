namespace DiskScout.Rules;

public class PythonVenvRule : ISpaceWasterRule
{
    /// <summary>A venv can be rebuilt, but only from its project's requirements, and some are in use.</summary>
    public WasterKind Kind => WasterKind.Review;

    public string Category => "Python Virtual Envs";

    /// <summary>
    /// Any folder with pyvenv.cfg (venv, virtualenv, uv and poetry all write it), whatever its name,
    /// and tox's .tox folder. A folder merely called venv is not enough.
    /// </summary>
    public bool Matches(TreeNode node) =>
        node.Markers.HasFlag(FolderMarkers.PyVenvCfg) ||
        node.Name.Equals(".tox", StringComparison.OrdinalIgnoreCase);

    public string GetDescription(TreeNode node) =>
        node.Markers.HasFlag(FolderMarkers.PyVenvCfg) ? "Python virtual environment" : "tox environments";

    public CleanupSuggestion CreateSuggestion(long totalSize) => new(
        Category,
        "Remove virtual environments no project uses any more (a project rebuilds one from its requirements)",
        totalSize,
        OperatingSystem.IsWindows()
            ? "Run in PowerShell: Remove-Item -Recurse -Force <venv folder>"
            : "Run in terminal: rm -rf <venv folder>");
}
