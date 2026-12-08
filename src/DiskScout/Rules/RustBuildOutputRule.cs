namespace DiskScout.Rules;

public class RustBuildOutputRule : ISpaceWasterRule
{
    public string Category => "Rust Build Output";

    /// <summary>target/ next to Cargo.toml.</summary>
    public bool Matches(TreeNode node) =>
        node.Name.Equals("target", StringComparison.OrdinalIgnoreCase) &&
        node.Parent?.Markers.HasFlag(FolderMarkers.CargoToml) == true;

    public string GetDescription(TreeNode node) => "Rust/Cargo build output";

    public CleanupSuggestion CreateSuggestion(long totalSize) => new(
        Category,
        "Clean Rust build artifacts",
        totalSize,
        OperatingSystem.IsWindows()
            ? "Run in PowerShell (inside project): cargo clean"
            : "Run in terminal (inside project): cargo clean");
}
