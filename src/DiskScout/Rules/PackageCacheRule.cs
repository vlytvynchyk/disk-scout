using static DiskScout.Rules.Relocation;

namespace DiskScout.Rules;

/// <summary>
/// A package manager's download cache, recognised by the tail of its path so it is found under
/// every user profile and on every OS (e.g. "AppData/Local/npm-cache" on Windows, "~/.npm" elsewhere),
/// and at the exact folder its environment variable moved it to (npm_config_cache, CARGO_HOME, ...).
/// Everything in these caches is downloaded again on demand.
/// </summary>
public sealed class PackageCacheRule(
    string category,
    string description,
    string action,
    string windowsCommand,
    string unixCommand,
    string[] pathTails,
    Func<IEnvironmentReader, IEnumerable<RelocatedPath>>? locate = null,
    Func<string, IReadOnlyList<string>, string>? relocate = null) : ISpaceWasterRule
{
    /// <summary>The folders environment variables moved this cache to; empty until <see cref="ForEnvironment"/>.</summary>
    public IReadOnlyList<RelocatedPath> Relocated { get; private init; } = [];

    /// <summary>This rule, also matching the folders the environment moved the cache to.</summary>
    public PackageCacheRule ForEnvironment(IEnvironmentReader environment) =>
        new(category, description, action, windowsCommand, unixCommand, pathTails, locate, relocate)
        {
            Relocated = locate?.Invoke(environment).Distinct().ToList() ?? [],
        };

    public string Category => category;

    public bool Matches(TreeNode node) =>
        PathTail.EndsWithAny(node.FullPath, pathTails) || RelocatedPaths.Contains(Relocated, node.FullPath);

    public string GetDescription(TreeNode node) =>
        RelocatedPaths.Find(Relocated, node.FullPath) is { } moved
            ? $"{description} (moved with {moved.Variable})"
            : description;

    public string? RelocationHint(string target, IReadOnlyList<string> paths) => relocate?.Invoke(target, paths);

    public CleanupSuggestion CreateSuggestion(long totalSize)
    {
        var command = OperatingSystem.IsWindows() ? windowsCommand : unixCommand;
        return new(
            Category,
            action,
            totalSize,
            (OperatingSystem.IsWindows() ? "Run in PowerShell: " : "Run in terminal: ") + command + MovedNote(command));
    }

    // The tools' own commands (npm cache clean, go clean, ...) follow the variables; commands that
    // delete ~ paths don't, so name the folders the variables moved the cache to.
    private string MovedNote(string command)
    {
        if (Relocated.Count == 0 || !command.Contains('~')) return "";

        return string.Concat(Relocated.GroupBy(r => r.Variable).Select(g =>
            $"\n         {g.Key} moved this cache: use {string.Join(", ", g.Select(r => Display(r.Path)))} in place of the ~ paths"));
    }

    private static string Display(string path) => OperatingSystem.IsWindows() ? path.Replace('/', '\\') : path;

    public static IReadOnlyList<PackageCacheRule> All { get; } =
    [
        new("npm Cache", "npm package cache",
            "Clear the npm cache",
            "npm cache clean --force",
            "npm cache clean --force",
            ["npm-cache", ".npm"],
            env => RelocatedPaths.Of(env, "npm_config_cache", "NPM_CONFIG_CACHE"),
            (target, _) => ClearThenSet("npm cache clean --force", "npm_config_cache", target, "npm")),

        // The store's default name, so a later scan still finds it by its tail.
        new("pnpm Store", "pnpm package store",
            "Remove packages that no project uses any more from the pnpm store",
            "pnpm store prune",
            "pnpm store prune",
            ["pnpm/store", ".pnpm-store"],
            relocate: (target, paths) =>
                Run($"pnpm config set store-dir \"{Folder(target, ".pnpm-store")}\" --global") +
                Then("Then delete the old store: " + Delete(paths))),

        new("Yarn Cache", "Yarn package cache",
            "Clear the Yarn cache",
            "yarn cache clean",
            "yarn cache clean",
            ["Yarn/Cache", ".cache/yarn", "Library/Caches/Yarn", ".yarn/berry/cache"],
            env => RelocatedPaths.Of(env, "YARN_CACHE_FOLDER"),
            (target, _) => ClearThenSet("yarn cache clean", "YARN_CACHE_FOLDER", target, "yarn")),

        new("pip Cache", "pip download and wheel cache",
            "Clear the pip cache",
            "pip cache purge",
            "pip cache purge",
            ["pip/Cache", ".cache/pip", "Library/Caches/pip"],
            env => RelocatedPaths.Of(env, "PIP_CACHE_DIR"),
            (target, _) => ClearThenSet("pip cache purge", "PIP_CACHE_DIR", target, "pip")),

        new("uv Cache", "uv package cache",
            "Clear the uv cache",
            "uv cache clean",
            "uv cache clean",
            ["uv/cache", ".cache/uv"],
            env => RelocatedPaths.Of(env, "UV_CACHE_DIR"),
            (target, _) => ClearThenSet("uv cache clean", "UV_CACHE_DIR", target, "uv")),

        // GRADLE_USER_HOME moves the whole Gradle home, settings included.
        new("Gradle Cache", "Gradle dependency cache and wrapper downloads",
            "Stop the Gradle daemons, then delete the Gradle caches",
            @"gradle --stop; Remove-Item -Recurse -Force ~\.gradle\caches, ~\.gradle\wrapper\dists",
            "gradle --stop && rm -rf ~/.gradle/caches ~/.gradle/wrapper/dists",
            [".gradle/caches", ".gradle/wrapper/dists"],
            env => RelocatedPaths.Under(env, "GRADLE_USER_HOME", "caches", "wrapper/dists"),
            (target, paths) =>
                Run("gradle --stop") +
                Then(SetVariable("GRADLE_USER_HOME", Folder(target, "gradle"))) +
                Then($"Copy gradle.properties and init.d from the old Gradle home to {Folder(target, "gradle")}, if you have them") +
                Then("Then delete the old caches: " + Delete(paths))),

        new("Maven Repository", "Maven local repository",
            "Delete the local Maven repository (dependencies download again on the next build)",
            @"Remove-Item -Recurse -Force ~\.m2\repository",
            "rm -rf ~/.m2/repository",
            [".m2/repository"],
            env => RelocatedPaths.FromJavaProperty(env, "MAVEN_OPTS", "maven.repo.local"),
            (target, paths) =>
                SetFirst("MAVEN_OPTS",
                    (OperatingSystem.IsWindows() ? "$env:MAVEN_OPTS" : "$MAVEN_OPTS") + $" -Dmaven.repo.local={Folder(target, "maven")}") +
                "   (keeps the options MAVEN_OPTS already has)" +
                Then("Then delete the old repository: " + Delete(paths))),

        new("Go Cache", "Go module and build cache",
            "Clear the Go module and build caches",
            "go clean -modcache -cache",
            "go clean -modcache -cache",
            ["go/pkg/mod", "go-build"],
            env => RelocatedPaths.Of(env, "GOMODCACHE", "GOCACHE")
                .Concat(RelocatedPaths.UnderFirst(env, "GOPATH", "pkg/mod")),
            (target, _) =>
                Run("go clean -modcache -cache   (empties the current location)") +
                Then(SetVariable("GOMODCACHE", Folder(target, "go/mod"))) +
                Then(SetVariable("GOCACHE", Folder(target, "go/build")))),

        // No steps to move: CARGO_HOME also holds the installed binaries (cargo, rustup, ...).
        new("Cargo Cache", "Cargo registry and git checkouts",
            "Delete downloaded crates (they download again on the next build)",
            @"Remove-Item -Recurse -Force ~\.cargo\registry, ~\.cargo\git",
            "rm -rf ~/.cargo/registry ~/.cargo/git",
            [".cargo/registry", ".cargo/git"],
            env => RelocatedPaths.Under(env, "CARGO_HOME", "registry", "git")),

        new("Cypress Cache", "Cypress binary cache",
            "Remove Cypress binaries other than the installed version",
            "npx cypress cache prune",
            "npx cypress cache prune",
            ["Cypress/Cache", ".cache/Cypress", "Library/Caches/Cypress"],
            env => RelocatedPaths.Of(env, "CYPRESS_CACHE_FOLDER"),
            (target, paths) => SetThenDelete("CYPRESS_CACHE_FOLDER", target, "cypress", paths,
                after: "Then run npx cypress install in your projects")),

        new("Playwright Browsers", "Playwright browser downloads",
            "Remove downloaded Playwright browsers (npx playwright install brings them back)",
            "npx playwright uninstall --all",
            "npx playwright uninstall --all",
            ["ms-playwright"],
            env => RelocatedPaths.Of(env, "PLAYWRIGHT_BROWSERS_PATH"),
            (target, paths) => SetThenDelete("PLAYWRIGHT_BROWSERS_PATH", target, "playwright", paths,
                after: "Then run npx playwright install in your projects")),
    ];
}
