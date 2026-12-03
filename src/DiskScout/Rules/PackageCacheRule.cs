namespace DiskScout.Rules;

/// <summary>
/// A package manager's download cache, recognised by the tail of its path so it is found under
/// every user profile and on every OS (e.g. "AppData/Local/npm-cache" on Windows, "~/.npm" elsewhere).
/// Everything in these caches is downloaded again on demand.
/// </summary>
public sealed class PackageCacheRule(
    string category,
    string description,
    string action,
    string windowsCommand,
    string unixCommand,
    string[] pathTails) : ISpaceWasterRule
{
    public string Category => category;

    public bool Matches(TreeNode node) => PathTail.EndsWithAny(node.FullPath, pathTails);

    public string GetDescription(TreeNode node) => description;

    public CleanupSuggestion CreateSuggestion(long totalSize) => new(
        Category,
        action,
        totalSize,
        OperatingSystem.IsWindows()
            ? $"Run in PowerShell: {windowsCommand}"
            : $"Run in terminal: {unixCommand}");

    public static IReadOnlyList<PackageCacheRule> All { get; } =
    [
        new("npm Cache", "npm package cache",
            "Clear the npm cache",
            "npm cache clean --force",
            "npm cache clean --force",
            ["npm-cache", ".npm"]),

        new("pnpm Store", "pnpm package store",
            "Remove packages that no project uses any more from the pnpm store",
            "pnpm store prune",
            "pnpm store prune",
            ["pnpm/store", ".pnpm-store"]),

        new("Yarn Cache", "Yarn package cache",
            "Clear the Yarn cache",
            "yarn cache clean",
            "yarn cache clean",
            ["Yarn/Cache", ".cache/yarn", "Library/Caches/Yarn", ".yarn/berry/cache"]),

        new("pip Cache", "pip download and wheel cache",
            "Clear the pip cache",
            "pip cache purge",
            "pip cache purge",
            ["pip/Cache", ".cache/pip", "Library/Caches/pip"]),

        new("uv Cache", "uv package cache",
            "Clear the uv cache",
            "uv cache clean",
            "uv cache clean",
            ["uv/cache", ".cache/uv"]),

        new("Gradle Cache", "Gradle dependency cache and wrapper downloads",
            "Stop the Gradle daemons, then delete the Gradle caches",
            @"gradle --stop; Remove-Item -Recurse -Force ~\.gradle\caches, ~\.gradle\wrapper\dists",
            "gradle --stop && rm -rf ~/.gradle/caches ~/.gradle/wrapper/dists",
            [".gradle/caches", ".gradle/wrapper/dists"]),

        new("Maven Repository", "Maven local repository",
            "Delete the local Maven repository (dependencies download again on the next build)",
            @"Remove-Item -Recurse -Force ~\.m2\repository",
            "rm -rf ~/.m2/repository",
            [".m2/repository"]),

        new("Go Cache", "Go module and build cache",
            "Clear the Go module and build caches",
            "go clean -modcache -cache",
            "go clean -modcache -cache",
            ["go/pkg/mod", "go-build"]),

        new("Cargo Cache", "Cargo registry and git checkouts",
            "Delete downloaded crates (they download again on the next build)",
            @"Remove-Item -Recurse -Force ~\.cargo\registry, ~\.cargo\git",
            "rm -rf ~/.cargo/registry ~/.cargo/git",
            [".cargo/registry", ".cargo/git"]),

        new("Cypress Cache", "Cypress binary cache",
            "Remove Cypress binaries other than the installed version",
            "npx cypress cache prune",
            "npx cypress cache prune",
            ["Cypress/Cache", ".cache/Cypress", "Library/Caches/Cypress"]),

        new("Playwright Browsers", "Playwright browser downloads",
            "Remove downloaded Playwright browsers (npx playwright install brings them back)",
            "npx playwright uninstall --all",
            "npx playwright uninstall --all",
            ["ms-playwright"]),
    ];
}
