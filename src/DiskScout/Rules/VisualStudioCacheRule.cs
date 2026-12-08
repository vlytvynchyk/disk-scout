namespace DiskScout.Rules;

/// <summary>
/// The Visual Studio Installer's download cache: every package of every installed workload. The
/// folders starting with "_" are the installer's own (_Instances holds each installation's state),
/// so they are carved out: not counted, and never to be deleted.
/// </summary>
public class VisualStudioCacheRule : ISpaceWasterRule
{
    /// <summary>Without the cache, repairs and updates download the packages again.</summary>
    public WasterKind Kind => WasterKind.Review;

    public string Category => "Visual Studio Installer Cache";

    public bool Matches(TreeNode node) =>
        PathTail.EndsWithAny(node.FullPath, ["ProgramData/Microsoft/VisualStudio/Packages"]);

    public bool IsCarvedOut(TreeNode child) => child.Name.StartsWith('_');

    public string GetDescription(TreeNode node) => "Visual Studio Installer download cache (without its _ folders)";

    public CleanupSuggestion CreateSuggestion(long totalSize) => new(
        Category,
        "Turn off the Visual Studio Installer's download cache; repairs and updates then download what they need",
        totalSize,
        "Open Visual Studio Installer > Modify > Installation locations > clear \"Keep download cache after the installation\"\n" +
        "         Don't delete the folder by hand: _Instances in it holds each installation's state");
}
