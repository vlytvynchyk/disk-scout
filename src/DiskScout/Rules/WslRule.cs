namespace DiskScout.Rules;

public class WslRule : ISpaceWasterRule
{
    /// <summary>A WSL disk holds a whole distro; it is compacted or moved, not deleted.</summary>
    public WasterKind Kind => WasterKind.Info;

    public string Category => "WSL";

    // Every WSL 2 distro keeps its disk in an ext4.vhdx, wherever it lives: Store installs
    // (Packages\...\LocalState), `wsl --import`, custom install locations, and WSL-based tools
    // such as Podman or Rancher Desktop.
    public RuleTarget Target => RuleTarget.File;

    public bool Matches(TreeNode node) =>
        node.Name.Equals("ext4.vhdx", StringComparison.OrdinalIgnoreCase);

    public string GetDescription(TreeNode node) => "WSL virtual disk image";

    // wsl --manage --move moves a distro's disk and keeps the distro registered.
    public string? RelocationHint(string target, IReadOnlyList<string> paths) => OperatingSystem.IsWindows()
        ? Relocation.Run("wsl -l -v   (the distro names; Docker Desktop's disk moves in its own settings)") +
          Relocation.Then("wsl --shutdown") +
          Relocation.Then($"wsl --manage <distro> --move \"{Relocation.Folder(target, "WSL/<distro>")}\"")
        : null;

    public CleanupSuggestion CreateSuggestion(long totalSize) => new(
        Category,
        "Compact WSL virtual disk to reclaim unused space",
        totalSize,
        "Run in PowerShell as Administrator:\n" +
        "         wsl --shutdown\n" +
        "         diskpart\n" +
        "           select vdisk file=<path>\\ext4.vhdx\n" +
        "           attach vdisk readonly\n" +
        "           compact vdisk\n" +
        "           detach vdisk");
}
