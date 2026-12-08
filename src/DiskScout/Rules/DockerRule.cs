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

    public bool Matches(TreeNode node) => PathTail.EndsWithAny(node.FullPath, DataFolders);

    public string GetDescription(TreeNode node) => "Docker data";

    // On Windows, Docker Desktop keeps everything in a WSL virtual disk that never shrinks by
    // itself: pruning frees space inside docker_data.vhdx, but only compacting returns it to the drive.
    public CleanupSuggestion CreateSuggestion(long totalSize) => OperatingSystem.IsWindows()
        ? new(
            Category,
            "Remove unused Docker data, then compact Docker's virtual disk (pruning alone does not shrink docker_data.vhdx)",
            totalSize,
            "Run in PowerShell: docker system prune -a\n" +
            "         Then quit Docker Desktop and, in PowerShell as Administrator:\n" +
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
            "Run in terminal: docker system prune -a");

    private static string DockerDiskPath()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return string.IsNullOrEmpty(localAppData)
            ? @"<path>\docker_data.vhdx"
            : Path.Combine(localAppData, "Docker", "wsl", "disk", "docker_data.vhdx");
    }
}
