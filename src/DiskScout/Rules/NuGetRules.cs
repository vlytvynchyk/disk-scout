namespace DiskScout.Rules;

/// <summary>The global packages folder: every package version any project has restored.</summary>
public class NuGetPackagesRule : ISpaceWasterRule
{
    public string Category => "NuGet Packages";

    public bool Matches(TreeNode node) => PathTail.EndsWithAny(node.FullPath, [".nuget/packages"]);

    public string GetDescription(TreeNode node) => "NuGet global packages folder";

    public CleanupSuggestion CreateSuggestion(long totalSize) => new(
        Category,
        "Clear the NuGet global packages folder (the next restore downloads what it needs; packages from feeds you can no longer reach can't come back)",
        totalSize,
        (OperatingSystem.IsWindows() ? "Run in PowerShell: " : "Run in terminal: ") +
        "dotnet nuget locals global-packages --clear");
}

/// <summary>The HTTP cache keeps a second copy of every downloaded .nupkg.</summary>
public class NuGetHttpCacheRule : ISpaceWasterRule
{
    public string Category => "NuGet HTTP Cache";

    public bool Matches(TreeNode node) => PathTail.EndsWithAny(node.FullPath, ["NuGet/v3-cache", "NuGet/http-cache"]);

    public string GetDescription(TreeNode node) => "NuGet HTTP cache (downloaded .nupkg files)";

    public CleanupSuggestion CreateSuggestion(long totalSize) => new(
        Category,
        "Clear the NuGet HTTP cache",
        totalSize,
        (OperatingSystem.IsWindows() ? "Run in PowerShell: " : "Run in terminal: ") +
        "dotnet nuget locals http-cache --clear");
}
