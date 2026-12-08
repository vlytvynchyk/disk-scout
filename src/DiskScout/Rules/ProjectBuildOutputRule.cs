namespace DiskScout.Rules;

/// <summary>
/// Build output and build caches inside a project, recognised by the project file next to them
/// (the scanner's markers), so a folder that merely has the same name doesn't match.
/// </summary>
public sealed class ProjectBuildOutputRule(
    string category,
    string description,
    string action,
    string command,
    Func<TreeNode, bool> matches) : ISpaceWasterRule
{
    public string Category => category;

    public bool Matches(TreeNode node) => matches(node);

    public string GetDescription(TreeNode node) => $"{description}: {node.Name}/";

    public CleanupSuggestion CreateSuggestion(long totalSize) => new(
        Category,
        action,
        totalSize,
        (OperatingSystem.IsWindows() ? "Run in PowerShell (inside project): " : "Run in terminal (inside project): ") + command);

    public static IReadOnlyList<ProjectBuildOutputRule> All { get; } =
    [
        new("JavaScript Build Caches", "Front-end build output or cache",
            "Delete front-end build caches (.next, .turbo, .nx/cache, .angular/cache); the next build recreates them",
            (OperatingSystem.IsWindows() ? "Remove-Item -Recurse -Force <folder>" : "rm -rf <folder>") +
            "  (or Nx: npx nx reset; Angular: ng cache clean)",
            node =>
                (Named(node, ".next", ".turbo") && Has(node.Parent, FolderMarkers.PackageJson)) ||
                (Named(node, "cache") && Named(node.Parent, ".nx", ".angular") && Has(node.Parent?.Parent, FolderMarkers.PackageJson))),

        new("Gradle Build Output", "Gradle build output",
            "Clean Gradle build output",
            "./gradlew clean",
            node => Named(node, "build") && Has(node.Parent, FolderMarkers.GradleBuild)),

        new("Hugo Generated Resources", "Hugo's generated resources",
            "Delete Hugo's generated resources (processed images and styles); hugo generates them again",
            OperatingSystem.IsWindows() ? "Remove-Item -Recurse -Force resources/_gen" : "rm -rf resources/_gen",
            node => PathTail.EndsWithAny(node.FullPath, ["resources/_gen"])),
    ];

    private static bool Named(TreeNode? node, params string[] names) =>
        node != null && names.Any(n => node.Name.Equals(n, StringComparison.OrdinalIgnoreCase));

    private static bool Has(TreeNode? node, FolderMarkers marker) =>
        node != null && node.Markers.HasFlag(marker);
}
