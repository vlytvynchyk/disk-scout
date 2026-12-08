namespace DiskScout.Rules;

/// <summary>
/// Any folder with a CACHEDIR.TAG file (https://bford.info/cachedir/): its tool says it is a cache
/// it can rebuild. pytest, mypy, ruff, uv, Cargo and others write one. Registered after the specific
/// rules, so a Rust target/ or the uv cache keeps its own category; this catches the rest,
/// wherever it was moved.
/// </summary>
public class TaggedCacheRule : ISpaceWasterRule
{
    public string Category => "Tagged Caches";

    public bool Matches(TreeNode node) => node.Markers.HasFlag(FolderMarkers.CacheDirTag);

    public string GetDescription(TreeNode node) => $"{node.Name} (tagged as a cache with CACHEDIR.TAG)";

    public CleanupSuggestion CreateSuggestion(long totalSize) => new(
        Category,
        "Delete folders their tools tagged as caches (CACHEDIR.TAG); the tools rebuild them when needed",
        totalSize,
        OperatingSystem.IsWindows()
            ? "Run in PowerShell: Remove-Item -Recurse -Force <cache folder>"
            : "Run in terminal: rm -rf <cache folder>");
}
