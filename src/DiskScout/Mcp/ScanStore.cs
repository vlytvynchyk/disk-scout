namespace DiskScout.Mcp;

/// <summary>Runs a scan: the real <see cref="ScanRunner"/>, or a stand-in in tests.</summary>
public delegate Task<ScanReport> ScanRun(string path, ScanSettings settings, CancellationToken ct, Action<long, string> progress);

/// <summary>One scan the MCP server holds: running in the background, then its report in memory.</summary>
public sealed class ScanEntry
{
    private long _directoriesScanned;
    private ScanReport? _report;

    internal ScanEntry(string id, string path, ScanSettings settings)
    {
        Id = id;
        Path = path;
        Settings = settings;
    }

    public string Id { get; }
    public string Path { get; }
    public ScanSettings Settings { get; }
    public DateTimeOffset StartedAt { get; } = DateTimeOffset.Now;

    /// <summary>Folders read so far; the report's count once it is done.</summary>
    public long DirectoriesScanned => _report?.DirectoriesScanned ?? Interlocked.Read(ref _directoriesScanned);

    /// <summary>A folder the scan was reading a moment ago.</summary>
    public string? CurrentFolder { get; private set; }

    /// <summary>The report once the scan is done; replaced when part of it is rescanned.</summary>
    public ScanReport? Report
    {
        get { lock (Sync) return _report; }
        internal set { lock (Sync) _report = value; }
    }

    public Exception? Error { get; internal set; }

    public Task Completion { get; internal set; } = Task.CompletedTask;

    internal CancellationTokenSource Cancellation { get; } = new();

    /// <summary>Held while a rescan swaps part of the tree, and by readers of the tree.</summary>
    internal object Sync { get; } = new();

    public bool IsRunning => !Completion.IsCompleted;

    internal void OnProgress(long directories, string folder)
    {
        Interlocked.Exchange(ref _directoriesScanned, directories);
        CurrentFolder = folder;
    }
}

/// <summary>
/// The scans an MCP session started, newest first. Only the last few are kept: a scan of a whole
/// drive holds a large tree in memory.
/// </summary>
public sealed class ScanStore(ScanRun? run = null, int capacity = 3)
{
    private readonly ScanRun _run = run ?? ((path, settings, ct, progress) => ScanRunner.RunAsync(path, settings, ct, progress));
    private readonly List<ScanEntry> _entries = [];
    private int _nextId;

    /// <summary>Newest first.</summary>
    public IReadOnlyList<ScanEntry> Entries
    {
        get { lock (_entries) return [.. _entries]; }
    }

    /// <summary>Starts a scan in the background.</summary>
    public ScanEntry Start(string path, ScanSettings settings)
    {
        var entry = new ScanEntry(NewId(), path, settings);
        entry.Completion = Task.Run(async () =>
        {
            try
            {
                entry.Report = await _run(path, settings, entry.Cancellation.Token, entry.OnProgress);
            }
            catch (Exception e)
            {
                entry.Error = e;
            }
        });
        Keep(entry);
        return entry;
    }

    /// <summary>Holds a report that is already done (tests, and scans run elsewhere).</summary>
    public ScanEntry Add(ScanReport report)
    {
        var entry = new ScanEntry(NewId(), report.Path, report.Settings) { Report = report };
        Keep(entry);
        return entry;
    }

    /// <summary>The scan with this id, or the newest one.</summary>
    public ScanEntry? Get(string? id)
    {
        lock (_entries)
            return id == null ? _entries.FirstOrDefault() : _entries.FirstOrDefault(e => e.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The newest finished scan whose tree holds <paramref name="path"/>.</summary>
    public ScanEntry? FindFor(string path) =>
        Entries.FirstOrDefault(e => e.Report is { } report && TreePaths.Find(report.Root, path) != null);

    private string NewId() => $"scan-{Interlocked.Increment(ref _nextId)}";

    private void Keep(ScanEntry entry)
    {
        List<ScanEntry> dropped;
        lock (_entries)
        {
            _entries.Insert(0, entry);
            dropped = _entries.Skip(capacity).ToList();
            _entries.RemoveRange(Math.Min(capacity, _entries.Count), dropped.Count);
        }
        foreach (var old in dropped)
            old.Cancellation.Cancel();
    }
}

/// <summary>Finds nodes by path, whatever the slashes, and ignoring case on Windows.</summary>
public static class TreePaths
{
    public static TreeNode? Find(TreeNode root, string path)
    {
        var target = Normalize(path);
        var node = root;
        while (true)
        {
            var current = Normalize(node.FullPath);
            if (current.Equals(target, Comparison)) return node;
            if (!target.StartsWith(current + "/", Comparison)) return null;

            var next = node.Children.FirstOrDefault(c =>
            {
                var child = Normalize(c.FullPath);
                return child.Equals(target, Comparison) || target.StartsWith(child + "/", Comparison);
            });
            if (next == null) return null;
            node = next;
        }
    }

    /// <summary>Folder levels from the root down to <paramref name="node"/>.</summary>
    public static int Depth(TreeNode node)
    {
        var depth = 0;
        for (var n = node.Parent; n != null; n = n.Parent) depth++;
        return depth;
    }

    public static bool IsUnder(string path, string folder)
    {
        var (p, f) = (Normalize(path), Normalize(folder));
        return p.Equals(f, Comparison) || p.StartsWith(f + "/", Comparison);
    }

    private static StringComparison Comparison =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static string Normalize(string path)
    {
        var normalized = path.Replace('\\', '/');
        return normalized == "/" ? "" : normalized.TrimEnd('/');
    }
}
