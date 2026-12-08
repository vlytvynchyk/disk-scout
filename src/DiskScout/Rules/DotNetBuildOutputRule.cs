namespace DiskScout.Rules;

public class DotNetBuildOutputRule : ISpaceWasterRule
{
    public string Category => ".NET Build Output";

    /// <summary>bin/ or obj/ next to a .csproj, .fsproj or .vbproj file.</summary>
    public bool Matches(TreeNode node) =>
        (node.Name.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
         node.Name.Equals("obj", StringComparison.OrdinalIgnoreCase)) &&
        node.Parent?.Markers.HasFlag(FolderMarkers.DotNetProject) == true;

    public string GetDescription(TreeNode node) => $".NET {node.Name}/ folder";

    public CleanupSuggestion CreateSuggestion(long totalSize) => new(
        Category,
        "Clean .NET build artifacts",
        totalSize,
        OperatingSystem.IsWindows()
            ? "Run in PowerShell (inside project): dotnet clean"
            : "Run in terminal (inside project): dotnet clean");
}
