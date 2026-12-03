namespace DiskScout.Rules;

public class NuGetCacheRule : ISpaceWasterRule
{
    // The HTTP cache keeps a second copy of every downloaded .nupkg.
    private static readonly string[] HttpCacheTails = ["NuGet/v3-cache", "NuGet/http-cache"];

    public string Category => "NuGet Cache";

    public bool Matches(TreeNode node) =>
        IsGlobalPackagesFolder(node) || PathTail.EndsWithAny(node.FullPath, HttpCacheTails);

    public string GetDescription(TreeNode node) =>
        IsGlobalPackagesFolder(node) ? "NuGet package cache" : "NuGet HTTP cache";

    public CleanupSuggestion CreateSuggestion(long totalSize) => new(
        Category,
        "Clear NuGet package cache",
        totalSize,
        OperatingSystem.IsWindows()
            ? "Run in PowerShell: dotnet nuget locals all --clear"
            : "Run in terminal: dotnet nuget locals all --clear");

    private static bool IsGlobalPackagesFolder(TreeNode node) =>
        node.Name.Equals("packages", StringComparison.OrdinalIgnoreCase) &&
        node.FullPath.Contains(".nuget", StringComparison.OrdinalIgnoreCase);
}
