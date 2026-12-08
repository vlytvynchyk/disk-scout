namespace DiskScout.Rules;

/// <summary>
/// The global packages folder: every package version any project has restored. Found at
/// ~/.nuget/packages, or wherever NUGET_PACKAGES moved it.
/// </summary>
public class NuGetPackagesRule(IEnvironmentReader? environment = null) : ISpaceWasterRule
{
    private readonly IReadOnlyList<RelocatedPath> _relocated =
        environment == null ? [] : RelocatedPaths.Of(environment, "NUGET_PACKAGES").ToList();

    public string Category => "NuGet Packages";

    public bool Matches(TreeNode node) =>
        PathTail.EndsWithAny(node.FullPath, [".nuget/packages"]) || RelocatedPaths.Contains(_relocated, node.FullPath);

    public string GetDescription(TreeNode node) =>
        RelocatedPaths.Contains(_relocated, node.FullPath)
            ? "NuGet global packages folder (moved with NUGET_PACKAGES)"
            : "NuGet global packages folder";

    // Moved, not cleared: packages from feeds you can no longer reach wouldn't come back.
    public string? RelocationHint(string target, IReadOnlyList<string> paths)
    {
        var folder = Relocation.Folder(target, "nuget");
        var moves = paths.Select(path => OperatingSystem.IsWindows()
            ? $"robocopy \"{path}\" \"{folder}\" /E /MOVE /NFL /NDL /NP"
            : $"mkdir -p \"{folder}\" && cp -a \"{path}/.\" \"{folder}/\" && rm -rf \"{path}\"");

        return Relocation.Run("dotnet build-server shutdown   (and close Visual Studio)") +
               string.Concat(moves.Select(Relocation.Then)) +
               Relocation.Then(Relocation.SetVariable("NUGET_PACKAGES", folder));
    }

    public CleanupSuggestion CreateSuggestion(long totalSize) => new(
        Category,
        "Clear the NuGet global packages folder (the next restore downloads what it needs; packages from feeds you can no longer reach can't come back)",
        totalSize,
        (OperatingSystem.IsWindows() ? "Run in PowerShell: " : "Run in terminal: ") +
        "dotnet nuget locals global-packages --clear");
}

/// <summary>
/// The HTTP cache keeps a second copy of every downloaded .nupkg. Found by its default tails, or
/// wherever NUGET_HTTP_CACHE_PATH moved it.
/// </summary>
public class NuGetHttpCacheRule(IEnvironmentReader? environment = null) : ISpaceWasterRule
{
    private readonly IReadOnlyList<RelocatedPath> _relocated =
        environment == null ? [] : RelocatedPaths.Of(environment, "NUGET_HTTP_CACHE_PATH").ToList();

    public string Category => "NuGet HTTP Cache";

    public bool Matches(TreeNode node) =>
        PathTail.EndsWithAny(node.FullPath, ["NuGet/v3-cache", "NuGet/http-cache"]) || RelocatedPaths.Contains(_relocated, node.FullPath);

    public string GetDescription(TreeNode node) =>
        RelocatedPaths.Contains(_relocated, node.FullPath)
            ? "NuGet HTTP cache (moved with NUGET_HTTP_CACHE_PATH)"
            : "NuGet HTTP cache (downloaded .nupkg files)";

    public string? RelocationHint(string target, IReadOnlyList<string> paths) =>
        Relocation.ClearThenSet("dotnet nuget locals http-cache --clear", "NUGET_HTTP_CACHE_PATH", target, "nuget-http");

    public CleanupSuggestion CreateSuggestion(long totalSize) => new(
        Category,
        "Clear the NuGet HTTP cache",
        totalSize,
        (OperatingSystem.IsWindows() ? "Run in PowerShell: " : "Run in terminal: ") +
        "dotnet nuget locals http-cache --clear");
}
