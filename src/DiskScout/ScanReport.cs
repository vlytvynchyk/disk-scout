namespace DiskScout;

/// <summary>What to scan and how; the parts of the command line that shape a scan.</summary>
/// <param name="Depth">Folder levels kept in the tree (see <see cref="ScanOptions.MaxDepth"/>).</param>
/// <param name="Exclude">Folder names that are listed but not read.</param>
/// <param name="TopFiles">How many of the largest files to keep.</param>
/// <param name="Filter">Which space wasters to report.</param>
/// <param name="MoveTo">--move-to: each suggestion also gets the steps that move its locations under this folder.</param>
public sealed record ScanSettings(int Depth = 50, IReadOnlyCollection<string>? Exclude = null, int TopFiles = 20, WasterFilter? Filter = null,
    string? MoveTo = null);

/// <summary>
/// Everything one scan found: the tree, the analysis, the drive and what the scan couldn't see.
/// The text report, the JSON export, --compare and the MCP server all work from this.
/// </summary>
public sealed record ScanReport(
    string Path,
    ScanSettings Settings,
    TreeNode Root,
    AnalysisResult Analysis,
    DriveSnapshot? Drive,
    CoverageReport Coverage,
    DateTimeOffset StartedAt,
    TimeSpan Duration,
    long DirectoriesScanned,
    bool Complete);

public static class ScanRunner
{
    /// <summary>Scans <paramref name="path"/>, analyzes the tree and measures coverage.</summary>
    /// <param name="progress">Called now and then while scanning, with the folder count and a folder path.</param>
    /// <param name="scanningChanged">Called with true when the scan starts and false when it ends (analysis follows).</param>
    /// <param name="ct">Stops the scan; the report then holds the partial tree and <c>Complete</c> is false.</param>
    public static async Task<ScanReport> RunAsync(
        string path,
        ScanSettings settings,
        CancellationToken ct = default,
        Action<long, string>? progress = null,
        Action<bool>? scanningChanged = null)
    {
        path = PathNames.LongForm(System.IO.Path.GetFullPath(path));
        var exclude = settings.Exclude is { Count: > 0 }
            ? new HashSet<string>(settings.Exclude, StringComparer.OrdinalIgnoreCase)
            : null;

        var scanner = new Scanner(new ScanOptions(settings.Depth, ExcludeNames: exclude));
        if (progress != null)
            scanner.Progress += progress;

        var startedAt = DateTimeOffset.Now;
        var clock = System.Diagnostics.Stopwatch.StartNew();

        scanningChanged?.Invoke(true);
        TreeNode root;
        try
        {
            root = await scanner.ScanAsync(path, ct);
        }
        finally
        {
            scanningChanged?.Invoke(false);
        }
        var complete = !ct.IsCancellationRequested;

        var analysis = Analyze(root, settings);
        clock.Stop();

        var drive = DriveSnapshot.TryCapture(path);
        var coverage = Coverage.Compute(
            root.TotalSize,
            scanner.UnreadableFolders,
            drive,
            // With --exclude the gap would mostly be the excluded folders: don't claim it.
            isDriveRoot: Coverage.IsDriveRoot(path) && exclude == null,
            elevated: Environment.IsPrivilegedProcess,
            cloudOnlyBytes: root.CloudOnlySize);

        return new ScanReport(path, settings, root, analysis, drive, coverage,
            startedAt, clock.Elapsed, scanner.DirectoriesScanned, complete);
    }

    /// <summary>Runs the rules on a scanned tree (again, after part of it was rescanned).</summary>
    public static AnalysisResult Analyze(TreeNode root, ScanSettings settings)
    {
        // Duplicate clones and stale worktrees need the whole tree first, and a look at .git files.
        var rules = SpaceAnalyzer.CreateDefaultRules(SystemEnvironment.Instance, Insights.RepoInspector.Inspect(root));
        var analysis = new SpaceAnalyzer(settings.TopFiles, rules, settings.Filter).Analyze(root);
        return settings.MoveTo != null ? Rules.Relocation.Apply(analysis, settings.MoveTo, rules) : analysis;
    }
}
