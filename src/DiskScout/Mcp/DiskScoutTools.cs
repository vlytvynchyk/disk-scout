using System.ComponentModel;
using DiskScout.Report;
using DiskScout.Rules;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace DiskScout.Mcp;

/// <summary>Scans one folder again, down to the given number of levels: the real scanner, or a stand-in in tests.</summary>
public delegate Task<TreeNode> FolderScan(string path, int maxDepth, IReadOnlyCollection<string>? exclude, CancellationToken ct);

/// <summary>
/// The tools of <c>diskscout mcp</c>. All of them only read: none deletes or moves anything, and
/// the commands in their results are text for the user to review and run. Scans stay in memory
/// (<see cref="ScanStore"/>), so looking around a scanned tree needs no new scan.
/// </summary>
[McpServerToolType]
public sealed class DiskScoutTools(
    ScanStore store,
    TimeSpan? scanWait = null,
    FolderScan? scanFolder = null,
    Func<string, DriveSnapshot?>? captureDrive = null)
{
    private const string ReadOnlyNote =
        " DiskScout never deletes anything: commands in the result are text for the user to review and run.";

    private readonly TimeSpan _scanWait = scanWait ?? TimeSpan.FromSeconds(45);
    private readonly FolderScan _scanFolder = scanFolder ?? ScanFolder;
    private readonly Func<string, DriveSnapshot?> _captureDrive = captureDrive ?? DriveSnapshot.TryCapture;

    [McpServerTool(Name = "scan", Title = "Scan a drive or folder", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("Scans a drive or folder and keeps the result in memory for the other tools. Waits up to 45 seconds: " +
                 "a scan that finishes in time comes back complete, with a summary (sizes, space wasters per category and kind, largest folders and files, " +
                 "the drive, and coverage with the first unreadable folders). A longer one, such as a large system drive, has status 'running' and a scanId: " +
                 "call scan_status with it until it is complete.")]
    public async Task<ScanStatus> Scan(
        [Description("An absolute path: a drive (C:\\) or a folder.")] string path,
        [Description("Folder levels kept in the tree (default 50). Below it, folders are summed up but not listed, and rules don't look inside.")] int depth = 50,
        [Description("Folder names to skip, e.g. [\"node_modules\"].")] string[]? exclude = null,
        CancellationToken cancellationToken = default)
    {
        var full = Absolute(path);
        if (!Directory.Exists(full))
            throw new McpException($"'{path}' is not a drive or folder that exists.");
        if (depth < 0)
            throw new McpException("depth must be 0 or more.");

        var entry = store.Start(full, new ScanSettings(depth, exclude));
        await Task.WhenAny(entry.Completion, Task.Delay(_scanWait, cancellationToken));
        return Status(entry);
    }

    [McpServerTool(Name = "scan_status", Title = "Scan progress or summary", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("The progress of a scan (folders read so far), or its summary once it is complete. Without scanId, the newest scan.")]
    public ScanStatus GetScanStatus(
        [Description("The scanId that scan returned.")] string? scanId = null) =>
        Status(store.Get(scanId) ?? throw new McpException(scanId == null ? "No scan yet: call scan first." : $"No scan '{scanId}'."));

    [McpServerTool(Name = "children", Title = "Folder sizes from a scan", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("The folders and large files inside a path, from a scan in memory (no new scan), largest first, with sizes and each folder's newest write. " +
                 "Smaller items are summed up in otherSize and otherCount.")]
    public JsonTreeNode Children(
        [Description("An absolute path inside a scanned drive or folder.")] string path,
        [Description("Levels to list (1-5, default 1).")] int levels = 1,
        [Description("Leave out items smaller than this (default 1MB; e.g. 100MB, 1GB).")] string minSize = "1MB",
        [Description("The scan to read (default: the newest one that holds the path).")] string? scanId = null)
    {
        if (levels is < 1 or > 5)
            throw new McpException("levels must be 1 to 5.");
        if (!SizeParser.TryParse(minSize, out var minBytes))
            throw new McpException($"minSize '{minSize}' isn't a size: use e.g. 500KB, 10MB, 1.5GB.");

        var (entry, _, node) = Locate(path, scanId);
        lock (entry.Sync)
            return Exporter.ToJsonTree(node, levels, minBytes);
    }

    [McpServerTool(Name = "wasters", Title = "Space wasters found", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("Space wasters a scan found (caches, build output, VM disks, duplicate clones, ...), largest first, with the cleanup suggestion for each category. " +
                 "kind says what deleting means: reclaimable (downloads or rebuilds on demand), review (may lose something), info (context only)." + ReadOnlyNote)]
    public WastersResult Wasters(
        [Description("Rule ids or category names, comma-separated (e.g. nuget-packages,node-modules).")] string? category = null,
        [Description("reclaimable, review or info.")] string? kind = null,
        [Description("Only locations with no write in this time: 90d, 12w, 6m, 1y.")] string? olderThan = null,
        [Description("Most locations to list (default 50; 0 for all).")] int limit = 50,
        [Description("The scan to read (default: the newest).")] string? scanId = null)
    {
        var categories = category?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (categories is { Length: > 0 } && WasterFilter.Unknown(categories, SpaceAnalyzer.DefaultRules) is { Count: > 0 } unknown)
            throw new McpException($"Unknown category: {string.Join(", ", unknown)}. Use a rule id: {string.Join(", ", SpaceAnalyzer.DefaultRules.Select(r => r.Id).Distinct())}.");

        WasterKind? wantedKind = null;
        if (kind != null)
            wantedKind = Enum.TryParse<WasterKind>(kind, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed)
                ? parsed
                : throw new McpException($"kind must be reclaimable, review or info (got '{kind}').");

        DateTime? cutoff = null;
        if (olderThan != null)
            cutoff = AgeParser.TryParseCutoff(olderThan, DateTime.UtcNow, out var since)
                ? since
                : throw new McpException($"olderThan '{olderThan}' isn't an age: use e.g. 90d, 12w, 6m, 1y.");

        var (entry, report) = Finished(scanId);
        var filter = new WasterFilter(cutoff, categories);
        var rules = SpaceAnalyzer.DefaultRules.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First());

        lock (entry.Sync)
        {
            var matching = report.Analysis.SpaceWasters
                .Where(w => wantedKind == null || w.Kind == wantedKind)
                .Where(w => !rules.TryGetValue(w.RuleId, out var rule) || filter.Includes(rule, w.NewestWrite))
                .OrderByDescending(w => w.Size)
                .ToList();
            var shown = limit > 0 ? matching.Take(limit).ToList() : matching;
            var ids = shown.Select(w => w.RuleId).ToHashSet();

            return new WastersResult(
                matching.Count,
                shown.Select(Exporter.ToJson).ToList(),
                report.Analysis.Suggestions.Where(s => ids.Contains(s.RuleId)).Select(Exporter.ToJson).ToList());
        }
    }

    [McpServerTool(Name = "explain", Title = "Why a path is or isn't reported", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("Explains one path from a scan: its size, files, newest write, and which space-waster rule claims it (with the cleanup suggestion), " +
                 "or that it is inside a reported folder, or that no rule matches (then the space wasters inside it)." + ReadOnlyNote)]
    public ExplainResult Explain(
        [Description("An absolute path inside a scanned drive or folder.")] string path,
        [Description("The scan to read (default: the newest one that holds the path).")] string? scanId = null)
    {
        var (entry, report, node) = Locate(path, scanId);
        lock (entry.Sync)
        {
            var wasters = report.Analysis.SpaceWasters;
            // The innermost reported folder that holds the path: a carved-out child (Temp\claude)
            // is reported on its own, inside its parent's match.
            var match = wasters
                .Where(w => TreePaths.IsUnder(node.FullPath, w.Path))
                .MaxBy(w => w.Path.Length);

            var result = new ExplainResult
            {
                Path = node.FullPath,
                IsDirectory = node.IsDirectory,
                Size = node.TotalSize,
                Files = node.FileCount,
                Directories = node.DirectoryCount,
                NewestWrite = node.NewestWrite is DateTime written ? new DateTimeOffset(written, TimeSpan.Zero) : null,
                Denied = node.AccessDenied,
                Link = node.IsSymlink,
                Truncated = node.Truncated,
            };

            if (match != null)
            {
                var suggestion = report.Analysis.Suggestions.FirstOrDefault(s => s.RuleId == match.RuleId);
                var exact = TreePaths.IsUnder(match.Path, node.FullPath);
                return result with
                {
                    Match = new ExplainMatch(match.Category, match.RuleId, match.Kind, match.Path, match.Size, match.Description,
                        suggestion == null ? null : Exporter.ToJson(suggestion)),
                    Note = exact
                        ? $"Reported as {match.Category} ({Kind(match.Kind)})."
                        : $"Inside {match.Path}, which is reported as {match.Category} ({Kind(match.Kind)}): counted there, not on its own.",
                };
            }

            var inside = wasters
                .Where(w => TreePaths.IsUnder(w.Path, node.FullPath))
                .GroupBy(w => w.RuleId)
                .Select(g => new CategoryTotal(g.First().Category, g.Key, g.First().Kind, g.Sum(w => w.Size), g.Count()))
                .OrderByDescending(c => c.Size)
                .ToList();

            var note =
                node.IsSymlink ? "A link (symlink or junction): listed, but not followed, so its target's size isn't counted here." :
                node.AccessDenied ? "DiskScout couldn't read this folder (access denied); a scan run as Administrator (or root) includes it." :
                !node.IsDirectory ? "A file that no rule matches." :
                inside.Count > 0 ? $"No rule matches this folder itself; the space wasters inside it add up to {Renderer.FormatSize(inside.Sum(c => c.Size))}." :
                "No rule matches this folder or anything in it.";
            if (node.Truncated)
                note += " It is at the scan's depth limit: its contents were summed up, but rules didn't look inside.";

            return result with { Note = note, WastersInside = inside };
        }
    }

    [McpServerTool(Name = "rescan", Title = "Scan one folder again", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("Scans one folder of an earlier scan again, after the user cleaned something up, and updates the scan in memory. " +
                 "Returns the folder's size before and after, and the change in the drive's free space since the scan (or the last rescan).")]
    public async Task<RescanResult> Rescan(
        [Description("An absolute folder path inside a scanned drive or folder (the scanned path itself rescans everything).")] string path,
        [Description("The scan to update (default: the newest one that holds the path).")] string? scanId = null,
        CancellationToken cancellationToken = default)
    {
        var (entry, report, node) = Locate(path, scanId);
        if (!node.IsDirectory)
            throw new McpException($"'{path}' is a file: rescan the folder it is in.");

        long sizeBefore;
        int depth;
        lock (entry.Sync)
        {
            sizeBefore = node.TotalSize;
            depth = Math.Max(0, report.Settings.Depth - TreePaths.Depth(node));
        }

        var fresh = await _scanFolder(node.FullPath, depth, report.Settings.Exclude, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested(); // a stopped rescan is partial: keep the old tree

        lock (entry.Sync)
        {
            var current = entry.Report!;
            var target = TreePaths.Find(current.Root, node.FullPath)
                ?? throw new McpException($"'{path}' is no longer in scan {entry.Id}.");

            fresh.Name = target.Name;
            var root = current.Root;
            if (target.Parent is { } parent)
                parent.Children[parent.Children.IndexOf(target)] = fresh;
            else
                root = fresh;
            root.ComputeTotals();

            var drive = _captureDrive(current.Path);
            entry.Report = current with
            {
                Root = root,
                Analysis = ScanRunner.Analyze(root, current.Settings),
                Drive = drive ?? current.Drive,
            };

            var before = current.Drive;
            return new RescanResult(
                entry.Id,
                fresh.FullPath,
                sizeBefore,
                fresh.TotalSize,
                fresh.TotalSize - sizeBefore,
                before != null && drive != null
                    ? new JsonDriveChange(drive.Name, before.FreeBytes, drive.FreeBytes, drive.FreeBytes - before.FreeBytes)
                    : null);
        }
    }

    [McpServerTool(Name = "relocation_plan", Title = "Steps to move caches to another drive", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("For the categories of a scan that can be moved rather than deleted (package caches through their environment variables, WSL distros, Docker Desktop's disk): " +
                 "the steps to move them under a target folder, e.g. on another drive. Locations already under the target are left out." + ReadOnlyNote)]
    public List<RelocationStep> RelocationPlan(
        [Description("An absolute folder to move to, e.g. D:\\packages.")] string target,
        [Description("The scan to read (default: the newest).")] string? scanId = null)
    {
        if (!Path.IsPathFullyQualified(target))
            throw new McpException($"target must be an absolute path (got '{target}').");

        var (entry, report) = Finished(scanId);
        lock (entry.Sync)
        {
            var planned = Relocation.Apply(report.Analysis, target);
            return planned.Suggestions
                .Where(s => s.Relocate != null)
                .Select(s => new RelocationStep(
                    s.Category, s.RuleId, s.Kind, s.PotentialSavings,
                    report.Analysis.SpaceWasters
                        .Where(w => w.RuleId == s.RuleId && !TreePaths.IsUnder(w.Path, target))
                        .Select(w => w.Path)
                        .ToList(),
                    s.Relocate!))
                .ToList();
        }
    }

    private static ScanStatus Status(ScanEntry entry)
    {
        if (entry.Error is { } error)
            return new(entry.Id, "failed", entry.Path, entry.StartedAt, entry.DirectoriesScanned, Error: error.Message);
        if (entry.IsRunning || entry.Report is null)
            return new(entry.Id, "running", entry.Path, entry.StartedAt, entry.DirectoriesScanned, entry.CurrentFolder);

        lock (entry.Sync)
        {
            var report = entry.Report;
            return new(entry.Id, report.Complete ? "complete" : "cancelled", entry.Path, entry.StartedAt, report.DirectoriesScanned,
                Summary: Summarize(report));
        }
    }

    /// <summary>Unreadable folders a summary lists; coverage.unreadableCount counts them all.</summary>
    public const int SummaryUnreadableFolders = 10;

    private static ScanSummary Summarize(ScanReport report)
    {
        var json = Exporter.BuildJson(report, new ExportOptions(TreeLevels: 1, MinSize: 0));
        var wasters = report.Analysis.SpaceWasters;
        long Total(WasterKind kind) => wasters.Where(w => w.Kind == kind).Sum(w => w.Size);

        return new ScanSummary(
            report.Root.TotalSize,
            report.Root.FileCount,
            report.Root.DirectoryCount,
            (long)report.Duration.TotalMilliseconds,
            json.Drive,
            // The shallowest few: a system drive has hundreds (Windows Error Reporting folders and
            // the like), which would fill an agent's context on every status call.
            json.Coverage is { } coverage
                ? coverage with { Unreadable = [.. coverage.Unreadable.Take(SummaryUnreadableFolders)] }
                : null,
            new KindTotals(Total(WasterKind.Reclaimable), Total(WasterKind.Review), Total(WasterKind.Info)),
            wasters
                .GroupBy(w => w.RuleId)
                .Select(g => new CategoryTotal(g.First().Category, g.Key, g.First().Kind, g.Sum(w => w.Size), g.Count()))
                .OrderByDescending(c => c.Size)
                .Take(15)
                .ToList(),
            json.TopDirectories.Take(10).ToList(),
            json.LargestFiles.Take(10).ToList());
    }

    /// <summary>The scan, its report and the node for a path, or an error the agent can act on.</summary>
    private (ScanEntry Entry, ScanReport Report, TreeNode Node) Locate(string path, string? scanId)
    {
        path = Absolute(path);
        var entry = scanId != null
            ? store.Get(scanId) ?? throw new McpException($"No scan '{scanId}'.")
            : store.FindFor(path) ?? throw new McpException(NoScanFor(path));

        if (entry.Report is not { } report)
            throw new McpException($"Scan {entry.Id} is still running ({entry.DirectoriesScanned} folders so far): call scan_status until it is complete.");

        lock (entry.Sync)
        {
            var node = TreePaths.Find(report.Root, path)
                ?? throw new McpException(NotInScan(path, entry.Id, report.Path));
            return (entry, report, node);
        }
    }

    private (ScanEntry Entry, ScanReport Report) Finished(string? scanId)
    {
        var entry = store.Get(scanId)
            ?? throw new McpException(scanId == null ? "No scan yet: call scan first." : $"No scan '{scanId}'.");
        return entry.Report is { } report
            ? (entry, report)
            : throw new McpException($"Scan {entry.Id} is still running ({entry.DirectoriesScanned} folders so far): call scan_status until it is complete.");
    }

    private string NoScanFor(string path)
    {
        var entries = store.Entries;
        if (entries.FirstOrDefault(e => e.Report == null && TreePaths.IsUnder(path, e.Path)) is { } running)
            return $"Scan {running.Id} of {running.Path} is still running ({running.DirectoriesScanned} folders so far): call scan_status until it is complete.";

        // A finished scan covers the path, but its tree has no node for it.
        if (entries.FirstOrDefault(e => e.Report is { } r && TreePaths.IsUnder(path, r.Path)) is { Report: { } report } covering)
            return NotInScan(path, covering.Id, report.Path);

        return $"No scan holds '{path}': call scan with it (or a folder above it) first.";
    }

    private static string NotInScan(string path, string scanId, string scanPath) =>
        $"'{path}' is not in scan {scanId} of {scanPath}. Either it didn't exist then (rescan its folder to pick it up), " +
        "or it is a file under 100 MB (counted in its folder, which children and explain show), " +
        "or it is below the scan's depth, inside an excluded folder, or inside a link (links aren't followed).";

    // GetFullPath spells a path the way the scanner does: on Windows it expands 8.3 short names
    // (C:\Users\JOHNDO~1), which a tree lookup would otherwise miss.
    private static string Absolute(string path) =>
        Path.IsPathFullyQualified(path) ? Path.GetFullPath(path)
        : path.StartsWith('/') ? path
        : throw new McpException($"Use an absolute path (got '{path}').");

    private static string Kind(WasterKind kind) => kind switch
    {
        WasterKind.Reclaimable => "reclaimable",
        WasterKind.Review => "needs review",
        _ => "shown for context",
    };

    private static Task<TreeNode> ScanFolder(string path, int maxDepth, IReadOnlyCollection<string>? exclude, CancellationToken ct)
    {
        var names = exclude is { Count: > 0 } ? new HashSet<string>(exclude, StringComparer.OrdinalIgnoreCase) : null;
        return new Scanner(new ScanOptions(maxDepth, ExcludeNames: names)).ScanAsync(path, ct);
    }
}
