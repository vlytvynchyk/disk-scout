namespace DiskScout.Rules;

public class CrashDumpRule : ISpaceWasterRule
{
    // Path tails rather than bare names, so that e.g. a "minidump" folder in a crash-reporting
    // library's source tree is not flagged.
    private static readonly string[] DumpFolders =
    [
        "Windows/Minidump",
        "Windows/LiveKernelReports",
        "AppData/Local/CrashDumps",
        "WER/ReportArchive",
        "WER/ReportQueue",
    ];

    public string Category => "Crash Dumps";

    public RuleTarget Target => RuleTarget.Directory | RuleTarget.File;

    // Files: any .dmp of 100 MB or more (smaller files have no nodes): the kernel's MEMORY.DMP, and
    // the process dumps that debuggers, Task Manager and crash handlers leave behind.
    public bool Matches(TreeNode node) =>
        node.IsDirectory
            ? PathTail.EndsWithAny(node.FullPath, DumpFolders)
            : node.Name.EndsWith(".dmp", StringComparison.OrdinalIgnoreCase);

    public string GetDescription(TreeNode node) =>
        node.IsDirectory ? "Crash dumps and error reports"
        : PathTail.EndsWithAny(node.FullPath, ["Windows/MEMORY.DMP"]) ? "Kernel memory dump"
        : "Memory dump";

    public CleanupSuggestion CreateSuggestion(long totalSize) => new(
        Category,
        "Delete crash dumps you don't need for troubleshooting",
        totalSize,
        "Run as Administrator: cleanmgr /d C:  then \"Clean up system files\" > \"System error memory dump files\"\n" +
        "         or in PowerShell as Administrator: Remove-Item <path> -Recurse -Force");
}
