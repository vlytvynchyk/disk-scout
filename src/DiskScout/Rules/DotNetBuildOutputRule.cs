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

    // dotnet clean removes only what the current configuration built, so most of bin/ and obj/
    // stays: deleting the folders is what frees the space, and the next build recreates them.
    public CleanupSuggestion CreateSuggestion(long totalSize) => new(
        Category,
        "Delete bin/ and obj/ of projects you aren't working on (dotnet clean leaves most of them); the next build recreates them",
        totalSize,
        (OperatingSystem.IsWindows()
            ? "Run in PowerShell (inside project): Remove-Item -Recurse -Force bin, obj"
            : "Run in terminal (inside project): rm -rf bin obj") + "\n" +
        "         To list only the projects nobody built for 3 months: diskscout --category dotnet-build-output --older-than 3m --wasters-limit all");
}
