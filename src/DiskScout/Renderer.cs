namespace DiskScout;

/// <param name="Levels">Folder levels shown in the tree: 1 lists the folder's children, 2 also their children, and so on.</param>
/// <param name="NotWrittenSince">Set by --older-than: the wasters list says so and shows each location's last write.</param>
/// <param name="WastersLimit">Locations listed per space-waster category (--wasters-limit).</param>
public record RenderOptions(int Depth = 3, long MinimumSize = 1024 * 1024, bool NoColor = false, int Levels = 1,
    DateTime? NotWrittenSince = null, int WastersLimit = 5);

public class Renderer
{
    private readonly RenderOptions _options;
    private readonly ConsoleIO _io;
    private int _consoleWidth;
    private bool _progressShown;

    private const string FullBlock = "\u2588";
    private const string LightBlock = "\u2591";

    public Renderer(RenderOptions? options = null, ConsoleIO? io = null)
    {
        _options = options ?? new RenderOptions();
        _io = io ?? ConsoleIO.Standard;
        try { _consoleWidth = Console.WindowWidth; }
        catch { _consoleWidth = 120; }
        if (_consoleWidth < 60) _consoleWidth = 60;
    }

    // ANSI color helpers
    private string Red(string s) => _options.NoColor ? s : $"\x1b[91m{s}\x1b[0m";
    private string Yellow(string s) => _options.NoColor ? s : $"\x1b[93m{s}\x1b[0m";
    private string Green(string s) => _options.NoColor ? s : $"\x1b[32m{s}\x1b[0m";
    private string Cyan(string s) => _options.NoColor ? s : $"\x1b[36m{s}\x1b[0m";
    private string Gray(string s) => _options.NoColor ? s : $"\x1b[90m{s}\x1b[0m";
    private string Bold(string s) => _options.NoColor ? s : $"\x1b[1m{s}\x1b[0m";
    private string DimWhite(string s) => _options.NoColor ? s : $"\x1b[37m{s}\x1b[0m";

    private string Colorize(string s, long size)
    {
        if (size >= 1L * 1024 * 1024 * 1024) return Red(s);
        if (size >= 100L * 1024 * 1024) return Yellow(s);
        if (size >= 10L * 1024 * 1024) return DimWhite(s);
        return Green(s);
    }

    public void RenderHeader(string path, TreeNode root, CoverageReport? coverage = null)
    {
        _io.Out.WriteLine();
        _io.Out.WriteLine(Bold($"  Disk Usage Analysis: {path}"));
        _io.Out.WriteLine(Bold($"  Total: {FormatSize(root.TotalSize)}  |  {Count(root.FileCount, "file", "files")}  |  {Count(root.DirectoryCount, "directory", "directories")}"));

        // Drive info
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(path)!);
            if (drive.IsReady)
            {
                var used = drive.TotalSize - drive.AvailableFreeSpace;
                var pct = 100.0 * used / drive.TotalSize;
                var barWidth = 40;
                var filled = (int)(barWidth * pct / 100);
                var bar = new string('\u2588', filled) + new string('\u2591', barWidth - filled);
                var color = pct > 90 ? Red(bar) : pct > 75 ? Yellow(bar) : Green(bar);

                _io.Out.WriteLine($"  Drive {drive.Name}  [{color}]  {pct:F1}% used  ({FormatSize(drive.AvailableFreeSpace)} free of {FormatSize(drive.TotalSize)})");
            }
        }
        catch { }

        if (coverage != null)
            RenderCoverage(coverage);

        _io.Out.WriteLine(new string('\u2500', Math.Min(_consoleWidth - 2, 100)));
    }

    /// <summary>
    /// What the scan couldn't see: for a whole drive, the gap between the drive's used space and the
    /// scanned total; for any scan, the folders that couldn't be read.
    /// </summary>
    public void RenderCoverage(CoverageReport coverage)
    {
        if (coverage.UsedBytes is long used && coverage.UnaccountedBytes is long gap)
        {
            if (gap >= 0)
                _io.Out.WriteLine($"  Scanned {FormatSize(coverage.ScannedBytes)} of {FormatSize(used)} used: " +
                    Yellow($"{FormatSize(gap)} is not in this scan") +
                    " (folders that couldn't be read, file-system metadata).");
            else
                _io.Out.WriteLine($"  Scanned {FormatSize(coverage.ScannedBytes)}, more than the {FormatSize(used)} the drive reports as used: " +
                    "files that share disk space (hard links, block-cloned copies) are counted once for each path.");
        }

        if (coverage.SharesBlocks)
            _io.Out.WriteLine("  Sizes are logical: on ReFS (Dev Drive), block-cloned copies share disk space, " +
                "so they take less space than these totals show.");

        if (coverage.CloudOnlyBytes > 0)
            _io.Out.WriteLine($"  Not counted: {FormatSize(coverage.CloudOnlyBytes)} of cloud-only files " +
                "(online-only placeholders, such as OneDrive's, take almost no space on this disk).");

        var unreadable = coverage.UnreadableFolders;
        if (unreadable.Count == 0) return;

        const int shown = 3;
        var list = string.Join(", ", unreadable.Take(shown));
        if (unreadable.Count > shown) list += $" and {unreadable.Count - shown:N0} more";

        var folders = unreadable.Count == 1 ? "folder" : "folders";
        var hint = coverage.Elevated ? ""
            : OperatingSystem.IsWindows() ? " Run as Administrator to include them."
            : " Run with sudo to include them.";
        _io.Out.WriteLine(Yellow($"  {unreadable.Count:N0} {folders} couldn't be read, so their contents are missing from the totals:") + $" {list}.{hint}");
    }

    /// <summary>
    /// What changed since a saved report (--compare): free space on the drive, the scanned total,
    /// the biggest changes as a tree as deep as the saved report goes, and the space-waster categories.
    /// </summary>
    public void RenderComparison(Comparison comparison, string beforeFile, bool sharesBlocks = false)
    {
        var when = comparison.BeforeStartedAt is DateTimeOffset t ? $"the scan of {t.ToLocalTime():yyyy-MM-dd HH:mm}" : "the saved scan";
        _io.Out.WriteLine();
        _io.Out.WriteLine(Bold($"  Changes since {when} ({beforeFile}):"));
        _io.Out.WriteLine();

        if (comparison.Drive is { } drive)
            _io.Out.WriteLine($"    {"Free space on " + drive.Name,-20}  {ColorFreed(FormatChange(drive.Change).PadLeft(11), drive.Change)}  ({FormatSize(drive.FreeBefore)} -> {FormatSize(drive.FreeAfter)})");
        _io.Out.WriteLine($"    {"Scanned total",-20}  {ColorFreed(FormatChange(comparison.TotalChange).PadLeft(11), -comparison.TotalChange)}  ({FormatSize(comparison.TotalBefore)} -> {FormatSize(comparison.TotalAfter)})");
        if (sharesBlocks)
            _io.Out.WriteLine("    On ReFS, free space can change by less than the totals: block-cloned copies share disk space.");

        _io.Out.WriteLine();
        if (!comparison.Tree.Children.Any(c => Math.Abs(c.Change) >= comparison.MinimumChange))
        {
            _io.Out.WriteLine($"    No folder or file changed by {FormatSize(comparison.MinimumChange)} or more.");
        }
        else
        {
            _io.Out.WriteLine(Bold("    Biggest changes:"));
            _io.Out.WriteLine($"    {ColorFreed(FormatChange(comparison.TotalChange).PadLeft(11), -comparison.TotalChange)}  {comparison.Tree.Path}");
            RenderChangeChildren(comparison.Tree, comparison.MinimumChange, level: 1);
        }

        if (comparison.Categories.Count > 0)
        {
            _io.Out.WriteLine();
            _io.Out.WriteLine(Bold("    Space wasters by category:"));
            foreach (var c in comparison.Categories)
                _io.Out.WriteLine($"    {ColorFreed(FormatChange(c.Change).PadLeft(11), -c.Change)}  {c.Category}  ({c.LocationsBefore} -> {Count(c.LocationsAfter, "location", "locations")})");
        }
        _io.Out.WriteLine();
    }

    private void RenderChangeChildren(ChangeNode node, long minimumChange, int level)
    {
        foreach (var child in node.Children.Where(c => Math.Abs(c.Change) >= minimumChange).Take(SubLevelItems))
        {
            var status = child.Status switch
            {
                ChangeStatus.Deleted => Gray("  (deleted)"),
                ChangeStatus.New => Gray("  (new)"),
                _ => "",
            };
            _io.Out.WriteLine($"    {ColorFreed(FormatChange(child.Change).PadLeft(11), -child.Change)}  {Indent(level)}{child.Name}{status}");
            RenderChangeChildren(child, minimumChange, level + 1);
        }
    }

    /// <summary>"+1.5 GB", "-200.0 MB", "0 B".</summary>
    public static string FormatChange(long change) =>
        (change > 0 ? "+" : change < 0 ? "-" : "") + FormatSize(Math.Abs(change));

    /// <summary>Green when <paramref name="freed"/> is positive (space came back), yellow when negative.</summary>
    private string ColorFreed(string s, long freed) => freed > 0 ? Green(s) : freed < 0 ? Yellow(s) : s;

    public void RenderTree(TreeNode node, int maxItems = 25)
    {
        _io.Out.WriteLine();
        _io.Out.WriteLine(Bold("  Largest directories and files:"));
        _io.Out.WriteLine();

        var children = node.Children
            .Where(c => c.TotalSize >= _options.MinimumSize)
            .Take(maxItems)
            .ToList();

        if (children.Count == 0)
        {
            RenderUnreadableChildren(node);
            _io.Out.WriteLine(node.Truncated
                ? "  This folder is at --depth: its contents are counted in the total but not listed. Scan it directly, or raise --depth, to see them."
                : "  No items above minimum size threshold.");
            return;
        }

        long maxSize = children.Max(c => c.TotalSize);

        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];
            var index = child.IsDirectory && !child.Name.StartsWith("[") ? i + 1 : (int?)null;
            RenderTreeRow(child, node, maxSize, index, level: 0);
            if (_options.Levels > 1 && child.IsDirectory)
                RenderSubtree(child, maxSize, level: 1);
        }

        RenderRemainder(node, children, level: 0);
        RenderUnreadableChildren(node);
        _io.Out.WriteLine();
    }

    private const int BarWidth = 24;
    private const int SubLevelItems = 10;

    /// <summary>The rows under a level-1 row with --levels 2 or more: the names are indented, the bars share one scale.</summary>
    private void RenderSubtree(TreeNode node, long maxSize, int level)
    {
        var children = node.Children
            .Where(c => c.TotalSize >= _options.MinimumSize)
            .Take(SubLevelItems)
            .ToList();

        foreach (var child in children)
        {
            RenderTreeRow(child, node, maxSize, index: null, level);
            if (level + 1 < _options.Levels && child.IsDirectory)
                RenderSubtree(child, maxSize, level + 1);
        }

        // Folders that couldn't be read have no size, so the filter above hides them.
        var denied = node.Children.Where(c => c.AccessDenied).ToList();
        foreach (var child in denied.Take(SubLevelItems))
            _io.Out.WriteLine($"        {new string(' ', BarWidth)}  {"?",10}  {"",6}  {Indent(level)}{Gray(child.Name + "/ (access denied)")}");
        if (denied.Count > SubLevelItems)
            _io.Out.WriteLine($"        {new string(' ', BarWidth)}  {"",10}  {"",6}  {Indent(level)}{Gray($"[{denied.Count - SubLevelItems:N0} more that couldn't be read]")}");

        RenderRemainder(node, children, level);
    }

    private void RenderTreeRow(TreeNode child, TreeNode parent, long maxSize, int? index, int level)
    {
        var pct = parent.TotalSize > 0 ? 100.0 * child.TotalSize / parent.TotalSize : 0;
        var filled = maxSize > 0 ? (int)(BarWidth * (double)child.TotalSize / maxSize) : 0;
        if (filled < 1 && child.TotalSize > 0) filled = 1;

        var bar = new string(FullBlock[0], filled) + new string(LightBlock[0], BarWidth - filled);
        var sizeStr = FormatSize(child.TotalSize).PadLeft(10);
        var pctStr = $"{pct,5:F1}%";

        var nameDisplay = child.Name;
        if (child.IsDirectory) nameDisplay += "/";
        if (child.IsSymlink) nameDisplay += " -> (link)";
        if (child.AccessDenied) nameDisplay += " (access denied)";

        var indexStr = index is int n ? $"  [{n,2}]" : "      ";

        var coloredBar = Colorize(bar, child.TotalSize);
        var coloredSize = Colorize(sizeStr, child.TotalSize);
        var coloredName = child.IsSymlink ? Cyan(nameDisplay)
                        : child.AccessDenied ? Gray(nameDisplay)
                        : nameDisplay;

        _io.Out.WriteLine($"{indexStr}  {coloredBar}  {coloredSize}  {pctStr}  {Indent(level)}{coloredName}");
    }

    /// <summary>The size of the children not listed, as one "[N more items]" row.</summary>
    private void RenderRemainder(TreeNode node, List<TreeNode> shown, int level)
    {
        var remainderSize = node.TotalSize - shown.Sum(c => c.TotalSize);
        if (remainderSize > _options.MinimumSize)
        {
            _io.Out.WriteLine($"        {new string(' ', BarWidth)}  {FormatSize(remainderSize),10}  {"",6}  {Indent(level)}{Gray($"[{Count(node.Children.Count - shown.Count, "more item", "more items")}]")}");
        }
    }

    private static string Indent(int level) => new(' ', 2 * level);

    /// <summary>
    /// Subfolders that couldn't be read count as 0 B, so the size filter would hide them: name them,
    /// whatever their (unknown) size.
    /// </summary>
    private void RenderUnreadableChildren(TreeNode node)
    {
        var denied = node.Children.Where(c => c.AccessDenied).Select(c => c.Name + "/").ToList();
        if (denied.Count == 0) return;

        const int shown = 10;
        var list = string.Join(", ", denied.Take(shown));
        if (denied.Count > shown) list += $" and {denied.Count - shown:N0} more";
        _io.Out.WriteLine(Gray($"        Couldn't read (size unknown): {list}"));
    }

    public void RenderLargestFiles(List<LargestFile> files)
    {
        if (files.Count == 0) return;

        _io.Out.WriteLine(Bold("  Largest files:"));
        _io.Out.WriteLine();

        foreach (var file in files)
        {
            var sizeStr = FormatSize(file.Size).PadLeft(10);
            var coloredSize = Colorize(sizeStr, file.Size);
            _io.Out.WriteLine($"    {coloredSize}  {file.Path}");
        }
        _io.Out.WriteLine();
    }

    public void RenderFileTypeDistribution(Dictionary<string, long> distribution, int topN = 15)
    {
        if (distribution.Count == 0) return;

        _io.Out.WriteLine(Bold("  File types by size:"));
        _io.Out.WriteLine();

        var top = distribution.Take(topN).ToList();
        long maxSize = top.Max(kv => kv.Value);
        int barWidth = 20;

        foreach (var (ext, size) in top)
        {
            var filled = (int)(barWidth * (double)size / maxSize);
            if (filled < 1) filled = 1;
            var bar = new string('\u2588', filled) + new string('\u2591', barWidth - filled);
            var coloredBar = Colorize(bar, size);
            _io.Out.WriteLine($"    {ext,-18} {coloredBar}  {FormatSize(size),10}");
        }

        if (distribution.Count > topN)
        {
            var rest = distribution.Skip(topN).Sum(kv => kv.Value);
            _io.Out.WriteLine($"    {"(other)",-18} {new string('\u2591', barWidth)}  {FormatSize(rest),10}");
        }
        _io.Out.WriteLine();
    }

    public void RenderSpaceWasters(List<SpaceWaster> wasters)
    {
        var since = _options.NotWrittenSince is DateTime cutoff
            ? $" with no writes since {cutoff.ToLocalTime():yyyy-MM-dd}"
            : null;

        if (wasters.Count == 0)
        {
            if (since != null)
            {
                _io.Out.WriteLine($"  No space wasters{since}.");
                _io.Out.WriteLine();
            }
            return;
        }

        _io.Out.WriteLine(Bold($"  Space wasters found{since}:"));
        _io.Out.WriteLine();

        var grouped = wasters
            .GroupBy(w => w.Category)
            .OrderByDescending(g => g.Sum(w => w.Size));

        foreach (var group in grouped)
        {
            var total = group.Sum(w => w.Size);
            var count = group.Count();
            var locations = count == 1 ? "location" : "locations";
            _io.Out.WriteLine($"    {Yellow(group.Key)}  ({Colorize(FormatSize(total), total)} total across {count} {locations})");

            foreach (var w in group.OrderByDescending(w => w.Size).Take(_options.WastersLimit))
            {
                var lastWrite = since == null ? ""
                    : w.NewestWrite is DateTime written ? $"  (last write {written.ToLocalTime():yyyy-MM-dd})"
                    : "  (empty)";
                _io.Out.WriteLine($"      {FormatSize(w.Size),10}  {Gray(w.Path)}{lastWrite}");
            }
            if (count > _options.WastersLimit)
                _io.Out.WriteLine($"      {Gray($"... and {count - _options.WastersLimit} more (--wasters-limit all lists them)")}");
            _io.Out.WriteLine();
        }
    }

    public void RenderSuggestions(List<CleanupSuggestion> suggestions)
    {
        if (suggestions.Count == 0) return;

        _io.Out.WriteLine(Bold("  Cleanup suggestions:"));
        _io.Out.WriteLine();

        // Adding up sizes only means something per kind: a Docker disk is not space to delete.
        var byKind = suggestions
            .GroupBy(s => s.Kind)
            .OrderBy(g => g.Key)
            .Select(g => $"{KindTotalLabel(g.Key)}: {FormatSize(g.Sum(s => s.PotentialSavings))}");
        _io.Out.WriteLine($"    {string.Join("  |  ", byKind)}");
        _io.Out.WriteLine();

        int i = 1;
        foreach (var s in suggestions)
        {
            var size = Colorize(FormatSize(s.PotentialSavings), s.PotentialSavings);
            var label = s.Kind switch
            {
                WasterKind.Review => Yellow("(needs review) "),
                WasterKind.Info => Gray("(for context) "),
                _ => "",
            };
            _io.Out.WriteLine($"    {i}. {label}{s.Action}");
            _io.Out.WriteLine(s.Kind == WasterKind.Info
                ? $"       Size: {size}"
                : $"       Potential savings: {size}");
            if (!string.IsNullOrEmpty(s.Command))
                _io.Out.WriteLine($"       Command: {Cyan(s.Command)}");
            if (!string.IsNullOrEmpty(s.Relocate))
                _io.Out.WriteLine($"       Or move it: {Cyan(s.Relocate)}");
            _io.Out.WriteLine();
            i++;
        }
    }

    private static string KindTotalLabel(WasterKind kind) => kind switch
    {
        WasterKind.Reclaimable => "Safe to reclaim",
        WasterKind.Review => "Needs review",
        _ => "Shown for context",
    };

    public int PromptDrillDown(TreeNode node)
    {
        var navigable = node.Children
            .Where(c => c.IsDirectory && !c.IsSymlink && !c.Name.StartsWith("["))
            .ToList();

        if (navigable.Count == 0)
        {
            _io.Out.WriteLine(Gray("  No subdirectories to drill into."));
            return -2;
        }

        while (true)
        {
            _io.Out.Write("  Enter number to drill into a directory, ");
            _io.Out.Write(Cyan("b"));
            _io.Out.Write(" to go back, ");
            _io.Out.Write(Cyan("q"));
            _io.Out.Write(" to quit: ");

            var input = _io.In.ReadLine()?.Trim();
            if (string.IsNullOrEmpty(input) || input.Equals("q", StringComparison.OrdinalIgnoreCase))
                return -2; // quit

            if (input.Equals("b", StringComparison.OrdinalIgnoreCase))
                return -1; // back

            if (int.TryParse(input, out int index))
            {
                var displayChildren = node.Children
                    .Where(c => c.TotalSize >= _options.MinimumSize)
                    .Take(25)
                    .ToList();

                if (index >= 1 && index <= displayChildren.Count)
                {
                    var selected = displayChildren[index - 1];
                    if (selected.IsDirectory && !selected.Name.StartsWith("["))
                        return node.Children.IndexOf(selected);
                }
            }

            _io.Out.WriteLine(Gray("  Invalid selection. Enter a directory number, 'b', or 'q'."));
        }
    }

    /// <summary>
    /// The live "Scanning..." line. It goes to stderr, and only when stderr is a terminal: in a
    /// file or a pipe the carriage-return frames would only be noise (and they name every folder).
    /// </summary>
    public void RenderProgress(long dirs, string currentPath)
    {
        if (_io.IsErrorRedirected) return;

        var truncated = TruncatePath(currentPath, _consoleWidth - 35);
        var text = $"  Scanning... {dirs:N0} directories  ";
        var padding = Math.Max(0, _consoleWidth - 1 - text.Length - truncated.Length);
        _io.Err.Write("\r" + text + Gray(truncated) + new string(' ', padding));
        _progressShown = true;
    }

    public void ClearProgress()
    {
        if (!_progressShown) return;

        _io.Err.Write("\r" + new string(' ', _consoleWidth - 1) + "\r");
        _progressShown = false;
    }

    /// <summary>"1 file", "2 files", "1,234 files".</summary>
    public static string Count(long count, string singular, string plural) =>
        $"{count:N0} {(count == 1 ? singular : plural)}";

    public static string FormatSize(long bytes)
    {
        if (bytes < 0) return "???";
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024):F1} MB";
        if (bytes < 1024L * 1024 * 1024 * 1024) return $"{bytes / (1024.0 * 1024 * 1024):F2} GB";
        return $"{bytes / (1024.0 * 1024 * 1024 * 1024):F2} TB";
    }

    private static string TruncatePath(string path, int maxLen)
    {
        if (path.Length <= maxLen) return path;
        if (maxLen < 10) return "...";
        return "..." + path[^(maxLen - 3)..];
    }
}
