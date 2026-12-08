namespace DiskScout.Rules;

/// <summary>
/// Disk images that a Store (MSIX) app keeps in its own data folder, AppData\Local\Packages\&lt;package&gt;,
/// such as the Claude desktop app's VM. They aren't Hyper-V disks, so Get-VM never lists them and they
/// look unused; the app manages them, and deleting one breaks the app or makes it download the image
/// again. WSL distros installed from the Store live there too, and the WSL rule claims them first.
/// </summary>
public class AppDiskImageRule : ISpaceWasterRule
{
    public WasterKind Kind => WasterKind.Info;

    public string Category => "App Disk Images";

    public RuleTarget Target => RuleTarget.File;

    public bool Matches(TreeNode node) => VirtualDiskRule.IsDiskImage(node) && PackageOf(node.FullPath) != null;

    public string GetDescription(TreeNode node) => $"Disk image of the {AppName(PackageOf(node.FullPath)!)} app";

    public CleanupSuggestion CreateSuggestion(long totalSize) => new(
        Category,
        "Leave apps' disk images alone: the app manages them. To get the space back, use the app's own settings, or uninstall it",
        totalSize,
        "");

    /// <summary>The package folder a path is in, below AppData\Local\Packages; null elsewhere.</summary>
    public static string? PackageOf(string path)
    {
        var segments = path.Split('/', '\\');
        // The package folder must hold the item: Packages\<package>\...\<file>.
        for (int i = 0; i + 4 < segments.Length; i++)
        {
            if (segments[i].Equals("AppData", StringComparison.OrdinalIgnoreCase) &&
                segments[i + 1].Equals("Local", StringComparison.OrdinalIgnoreCase) &&
                segments[i + 2].Equals("Packages", StringComparison.OrdinalIgnoreCase))
                return segments[i + 3];
        }
        return null;
    }

    /// <summary>A package folder is named &lt;app&gt;_&lt;publisher id&gt;: Claude_pzs8sxrjxfjjc is Claude.</summary>
    private static string AppName(string package)
    {
        var underscore = package.LastIndexOf('_');
        return underscore > 0 ? package[..underscore] : package;
    }
}
