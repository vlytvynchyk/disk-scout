using DiskScout.Report;

namespace DiskScout;

public enum ChangeStatus { Changed, Deleted, New }

/// <summary>One folder or file of the saved tree (or new next to one), before and after.</summary>
public sealed record ChangeNode(string Path, string Name, long Before, long After, ChangeStatus Status, List<ChangeNode> Children)
{
    public long Change => After - Before;
}

public sealed record CategoryChange(string Category, string? RuleId, long Before, long After, int LocationsBefore, int LocationsAfter)
{
    public long Change => After - Before;
}

/// <summary>Free space on the drive in both scans: the real measure of what a cleanup freed.</summary>
public sealed record DriveChange(string Name, long FreeBefore, long FreeAfter)
{
    public long Change => FreeAfter - FreeBefore;
}

/// <summary>What changed between a saved JSON report (--compare) and this scan.</summary>
public sealed record Comparison(
    DateTimeOffset? BeforeStartedAt,
    DriveChange? Drive,
    ChangeNode Tree,
    List<CategoryChange> Categories,
    long MinimumChange)
{
    public long TotalBefore => Tree.Before;
    public long TotalAfter => Tree.After;
    public long TotalChange => Tree.Change;

    /// <summary>Every compared folder and file below the root that changed by at least <see cref="MinimumChange"/>, largest change first.</summary>
    public List<ChangeNode> BiggestChanges()
    {
        var all = new List<ChangeNode>();
        void Collect(ChangeNode node)
        {
            foreach (var child in node.Children)
            {
                if (Math.Abs(child.Change) >= MinimumChange) all.Add(child);
                Collect(child);
            }
        }
        Collect(Tree);
        return all.OrderByDescending(c => Math.Abs(c.Change)).ToList();
    }
}

public static class ReportComparer
{
    private static readonly StringComparer Names =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>True when the two paths name the same folder (case-insensitive on Windows, trailing separator ignored).</summary>
    public static bool SamePath(string a, string b) =>
        Names.Equals(Normalize(a), Normalize(b));

    private static string Normalize(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    /// <summary>
    /// Compares the saved tree with the new one, as deep as the saved tree goes. Something listed in
    /// the saved tree and gone now is Deleted; something listed now under a folder whose children the
    /// saved tree lists, but not among them, is New (it was absent or under the saved report's
    /// minimum size).
    /// </summary>
    public static Comparison Build(JsonReport before, ScanReport after, long minimumChange)
    {
        var tree = Diff(before.Tree!, after.Root);

        DriveChange? drive = null;
        if (before.Drive is { } d && after.Drive is { } a && Names.Equals(d.Name, a.Name))
            drive = new DriveChange(a.Name, d.FreeBytes, a.FreeBytes);

        var categories = CategoryChanges(before.SpaceWasters, after.Analysis.SpaceWasters);

        return new Comparison(before.Scan?.StartedAt, drive, tree, categories, minimumChange);
    }

    private static ChangeNode Diff(JsonTreeNode before, TreeNode? after)
    {
        var children = new List<ChangeNode>();
        if (before.Children != null && after != null)
        {
            var afterByName = new Dictionary<string, TreeNode>(Names);
            foreach (var child in after.Children)
                afterByName.TryAdd(child.Name, child);

            var seen = new HashSet<string>(Names);
            foreach (var child in before.Children)
            {
                seen.Add(child.Name);
                children.Add(Diff(child, afterByName.GetValueOrDefault(child.Name)));
            }

            foreach (var child in after.Children)
            {
                if (!seen.Contains(child.Name) && child.TotalSize > 0)
                    children.Add(new ChangeNode(child.FullPath, child.Name, 0, child.TotalSize, ChangeStatus.New, []));
            }
        }
        else if (before.Children != null)
        {
            foreach (var child in before.Children)
                children.Add(Diff(child, null));
        }

        children.Sort((x, y) => Math.Abs(y.Change).CompareTo(Math.Abs(x.Change)));

        return new ChangeNode(
            after?.FullPath ?? before.Path,
            before.Name,
            before.Size,
            after?.TotalSize ?? 0,
            after == null ? ChangeStatus.Deleted : ChangeStatus.Changed,
            children);
    }

    private static List<CategoryChange> CategoryChanges(List<JsonSpaceWaster> before, List<SpaceWaster> after)
    {
        var changes = new Dictionary<string, (string? RuleId, long Before, long After, int CountBefore, int CountAfter)>(StringComparer.OrdinalIgnoreCase);

        foreach (var w in before)
        {
            var c = changes.GetValueOrDefault(w.Category);
            changes[w.Category] = (c.RuleId ?? w.RuleId, c.Before + w.Size, c.After, c.CountBefore + 1, c.CountAfter);
        }
        foreach (var w in after)
        {
            var c = changes.GetValueOrDefault(w.Category);
            changes[w.Category] = (w.RuleId, c.Before, c.After + w.Size, c.CountBefore, c.CountAfter + 1);
        }

        return changes
            .Select(kv => new CategoryChange(kv.Key, kv.Value.RuleId, kv.Value.Before, kv.Value.After, kv.Value.CountBefore, kv.Value.CountAfter))
            .Where(c => c.Change != 0 || c.LocationsBefore != c.LocationsAfter)
            .OrderByDescending(c => Math.Abs(c.Change))
            .ToList();
    }
}
