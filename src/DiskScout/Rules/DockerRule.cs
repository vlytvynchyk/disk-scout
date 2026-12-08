namespace DiskScout.Rules;

public class DockerRule : ISpaceWasterRule
{
    /// <summary>Docker's disk is reclaimed with docker system prune and by compacting the disk image, not by deleting files.</summary>
    public WasterKind Kind => WasterKind.Info;

    // Docker's own data folders only, not every folder named "docker" below AppData
    // (Python packages, VS Code's built-in Docker extension, ...).
    private static readonly string[] DataFolders =
    [
        "AppData/Local/Docker",
        "AppData/Roaming/Docker",
        "ProgramData/Docker",
    ];

    public string Category => "Docker";

    // The folders, and Docker Desktop's disk wherever it was moved (Settings > Resources >
    // Advanced > Disk image location), so it isn't taken for a VM's disk.
    public RuleTarget Target => RuleTarget.Directory | RuleTarget.File;

    public bool Matches(TreeNode node) =>
        node.IsDirectory
            ? PathTail.EndsWithAny(node.FullPath, DataFolders)
            : node.Name.Equals("docker_data.vhdx", StringComparison.OrdinalIgnoreCase);

    public string GetDescription(TreeNode node) => node.IsDirectory ? "Docker data" : "Docker Desktop's virtual disk";

    // Docker Desktop moves its own disk; on Linux the data root is the daemon's to configure.
    public string? RelocationHint(string target, IReadOnlyList<string> paths) => OperatingSystem.IsWindows()
        ? $"In Docker Desktop: Settings > Resources > Advanced > Disk image location: {Relocation.Folder(target, "Docker")}, then Apply & restart (it moves docker_data.vhdx itself)"
        : null;

    // On Windows, Docker Desktop keeps everything in a WSL virtual disk: pruning frees space inside
    // docker_data.vhdx, but only compacting returns it to the drive. Since 4.34, Docker Desktop
    // compacts the disk itself when you quit it, if it can return 16 GB or more (on the current,
    // single-distro layout); diskpart is the fallback.
    public CleanupSuggestion CreateSuggestion(long totalSize) => OperatingSystem.IsWindows()
        ? new(
            Category,
            "Remove unused Docker data, then let Docker Desktop compact its virtual disk (pruning alone does not shrink docker_data.vhdx)",
            totalSize,
            "Run in PowerShell: docker system df   (what is unused)\n" +
            "         docker system prune -a\n" +
            "         Then quit Docker Desktop: since 4.34 it compacts docker_data.vhdx when it quits, if it can return 16 GB or more. Scan again to check.\n" +
            "         If the disk didn't shrink, keep Docker Desktop closed and, in PowerShell as Administrator:\n" +
            "         wsl --shutdown\n" +
            "         diskpart\n" +
            $"           select vdisk file=\"{DockerDiskPath()}\"\n" +
            "           attach vdisk readonly\n" +
            "           compact vdisk\n" +
            "           detach vdisk")
        : new(
            Category,
            "Remove unused Docker images and containers",
            totalSize,
            "Run in terminal: docker system df   (what is unused)\n" +
            "         docker system prune -a");

    private static string DockerDiskPath()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return string.IsNullOrEmpty(localAppData)
            ? @"<path>\docker_data.vhdx"
            : Path.Combine(localAppData, "Docker", "wsl", "disk", "docker_data.vhdx");
    }
}
