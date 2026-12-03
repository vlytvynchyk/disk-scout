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

    private static readonly string[] DumpFiles = ["Windows/MEMORY.DMP"];

    public string Category => "Crash Dumps";

    public RuleTarget Target => RuleTarget.Directory | RuleTarget.File;

    public bool Matches(TreeNode node) =>
        PathTail.EndsWithAny(node.FullPath, node.IsDirectory ? DumpFolders : DumpFiles);

    public string GetDescription(TreeNode node) =>
        node.IsDirectory ? "Crash dumps and error reports" : "Kernel memory dump";

    public CleanupSuggestion CreateSuggestion(long totalSize) => new(
        Category,
        "Delete crash dumps you don't need for troubleshooting",
        totalSize,
        "Run as Administrator: cleanmgr /d C:  then \"Clean up system files\" > \"System error memory dump files\"\n" +
        "         or in PowerShell as Administrator: Remove-Item <path> -Recurse -Force");
}
