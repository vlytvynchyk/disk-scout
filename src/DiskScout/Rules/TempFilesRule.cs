namespace DiskScout.Rules;

public class TempFilesRule : ISpaceWasterRule
{
    /// <summary>
    /// Folders that apps keep in Temp on purpose: carved out of Temp, so they are neither counted
    /// nor deleted by the suggested command, and reported by their own rule.
    /// </summary>
    public static IReadOnlyList<string> KeptFolders { get; } = ["claude"];

    public string Category => "Temp Files";

    public bool Matches(TreeNode node) => IsTempFolder(node);

    /// <summary>A user's or Windows' Temp folder, or /tmp.</summary>
    public static bool IsTempFolder(TreeNode? node)
    {
        if (node == null || !node.IsDirectory) return false;

        if (PathTail.EndsWithAny(node.FullPath, ["AppData/Local/Temp", "Windows/Temp"]))
            return true;

        if (node.FullPath.TrimEnd('/') == "/tmp")
            return true;

        // This process's Temp folder, wherever TEMP (or TMPDIR) points.
        return node.FullPath.TrimEnd('/', '\\').Equals(
            ProcessTemp.Value,
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    /// <summary>
    /// Read once: Path.GetTempPath() can take half a millisecond, and every folder of a scan is
    /// checked. Long names, like the scanner's paths (%TEMP% often holds an 8.3 short name).
    /// </summary>
    private static readonly Lazy<string> ProcessTemp = new(() => PathNames.LongForm(Path.GetTempPath()).TrimEnd('/', '\\'));

    public bool IsCarvedOut(TreeNode child) =>
        KeptFolders.Contains(child.Name, StringComparer.OrdinalIgnoreCase);

    public string GetDescription(TreeNode node) => "Temporary files";

    public CleanupSuggestion CreateSuggestion(long totalSize)
    {
        var kept = string.Join(", ", KeptFolders.Select(n => $"'{n}'"));
        return new(
            Category,
            "Delete temporary files older than a week (newer ones may still be in use)",
            totalSize,
            OperatingSystem.IsWindows()
                ? $"Run in PowerShell: Get-ChildItem $env:TEMP -Force | Where-Object {{ $_.Name -notin {kept} -and $_.LastWriteTime -lt (Get-Date).AddDays(-7) }} | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue\n" +
                  "         For the system Temp folder, run the same in an elevated PowerShell with \"$env:SystemRoot/Temp\" in place of $env:TEMP"
                : $"Run in terminal (requires root): sudo find /tmp -mindepth 1 -maxdepth 1 -mtime +7 {string.Join(" ", KeptFolders.Select(n => $"! -name {n}"))} -exec rm -rf {{}} +");
    }
}
