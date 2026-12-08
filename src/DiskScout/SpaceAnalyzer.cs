using DiskScout.Rules;

namespace DiskScout;

public record SpaceWaster(string Category, string Path, long Size, string Description)
{
    public string RuleId { get; init; } = RuleIds.FromCategory(Category);
    public WasterKind Kind { get; init; } = WasterKind.Reclaimable;

    /// <summary>The newest last-write time (UTC) of anything in the location; null when it is empty.</summary>
    public DateTime? NewestWrite { get; init; }
}

public record CleanupSuggestion(string Category, string Action, long PotentialSavings, string Command)
{
    public string RuleId { get; init; } = RuleIds.FromCategory(Category);
    public WasterKind Kind { get; init; } = WasterKind.Reclaimable;

    /// <summary>The command has to run elevated: as Administrator on Windows, as root elsewhere.</summary>
    public bool RequiresAdmin =>
        Command.Contains("as Administrator", StringComparison.OrdinalIgnoreCase) ||
        Command.Contains("requires root", StringComparison.OrdinalIgnoreCase) ||
        Command.Contains("sudo ", StringComparison.Ordinal);
}
public record LargestFile(string Path, long Size);

public record AnalysisResult(
    List<SpaceWaster> SpaceWasters,
    List<LargestFile> LargestFiles,
    Dictionary<string, long> FileTypeDistribution,
    List<CleanupSuggestion> Suggestions);

public class SpaceAnalyzer
{
    private const long SuggestionMinThreshold = 50 * 1024 * 1024; // 50 MB

    private readonly int _topFilesCount;
    private readonly IReadOnlyList<ISpaceWasterRule> _rules;
    private readonly ISpaceWasterRule[] _directoryRules;
    private readonly ISpaceWasterRule[] _fileRules;
    private readonly WasterFilter _filter;

    private readonly PriorityQueue<LargestFile, long> _largestFiles = new();
    private readonly List<SpaceWaster> _wasters = [];
    private readonly Dictionary<string, long> _categoryTotals = new(StringComparer.OrdinalIgnoreCase);

    public SpaceAnalyzer(int topFilesCount = 20, IReadOnlyList<ISpaceWasterRule>? rules = null, WasterFilter? filter = null)
    {
        _topFilesCount = topFilesCount;
        _filter = filter ?? new WasterFilter();
        _rules = rules ?? DefaultRules;
        _directoryRules = _rules.Where(r => r.Target.HasFlag(RuleTarget.Directory)).ToArray();
        _fileRules = _rules.Where(r => r.Target.HasFlag(RuleTarget.File)).ToArray();
    }

    public static IReadOnlyList<ISpaceWasterRule> DefaultRules { get; } =
    [
        new NodeModulesRule(),
        new GitRepositoryRule(),
        new DotNetBuildOutputRule(),
        new NuGetCacheRule(),
        new PythonCacheRule(),
        new PythonVenvRule(),
        new RustBuildOutputRule(),
        new BrowserCacheRule(),
        new RecycleBinRule(),
        new TempFilesRule(),
        new DockerRule(),
        new WslRule(),
        new HibernationFileRule(),
        new WindowsUpgradeRule(),
        new CrashDumpRule(),
        .. PackageCacheRule.All,
    ];

    public AnalysisResult Analyze(TreeNode root)
    {
        WalkTree(root);

        var largest = new List<LargestFile>();
        while (_largestFiles.Count > 0)
            largest.Add(_largestFiles.Dequeue());
        largest.Reverse();

        var suggestions = BuildSuggestions();

        var typeDist = root.FilesByExtension
            .OrderByDescending(kv => kv.Value)
            .ToDictionary(kv => kv.Key, kv => kv.Value);

        return new AnalysisResult(_wasters, largest, typeDist, suggestions);
    }

    private void WalkTree(TreeNode node, bool claimed = false)
    {
        if (!node.IsDirectory)
        {
            VisitFile(node, claimed);
            return;
        }

        if (node.IsSymlink || node.AccessDenied) return;

        // Outermost match wins: once a directory is reported as a waster, nothing inside it is
        // checked again (__pycache__ inside a .venv, nested node_modules, a vhdx inside the Docker
        // folder), so the same bytes never count twice. Large files are still tracked.
        claimed = claimed || CheckRules(node, _directoryRules);

        foreach (var child in node.Children)
        {
            if (!child.IsDirectory)
                VisitFile(child, claimed);
        }

        foreach (var child in node.Children)
        {
            if (child.IsDirectory)
                WalkTree(child, claimed);
        }
    }

    private void VisitFile(TreeNode file, bool claimed)
    {
        TrackLargeFile(file);

        if (!claimed)
            CheckRules(file, _fileRules);
    }

    /// <summary>Reports the node under the first matching rule (one category per node).</summary>
    private bool CheckRules(TreeNode node, ISpaceWasterRule[] rules)
    {
        foreach (var rule in rules)
        {
            if (rule.Matches(node))
            {
                // Claimed either way: what the filter leaves out still hides what is inside it.
                if (_filter.Includes(node, rule))
                    AddWaster(rule, node);
                return true;
            }
        }
        return false;
    }

    private void AddWaster(ISpaceWasterRule rule, TreeNode node)
    {
        _wasters.Add(new SpaceWaster(rule.Category, node.FullPath, node.TotalSize, rule.GetDescription(node))
        {
            RuleId = rule.Id,
            Kind = rule.Kind,
            NewestWrite = node.NewestWrite,
        });

        if (_categoryTotals.TryGetValue(rule.Category, out var existing))
            _categoryTotals[rule.Category] = existing + node.TotalSize;
        else
            _categoryTotals[rule.Category] = node.TotalSize;
    }

    private void TrackLargeFile(TreeNode node)
    {
        if (node.TotalSize <= 0) return;

        var file = new LargestFile(node.FullPath, node.TotalSize);

        if (_largestFiles.Count < _topFilesCount)
        {
            _largestFiles.Enqueue(file, node.TotalSize);
        }
        else if (_largestFiles.TryPeek(out _, out long smallest) && node.TotalSize > smallest)
        {
            _largestFiles.DequeueEnqueue(file, node.TotalSize);
        }
    }

    private List<CleanupSuggestion> BuildSuggestions()
    {
        var rulesByCategory = new Dictionary<string, ISpaceWasterRule>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in _rules)
            rulesByCategory.TryAdd(rule.Category, rule);

        return _categoryTotals
            .Where(kv => kv.Value >= SuggestionMinThreshold)
            .OrderByDescending(kv => kv.Value)
            .Where(kv => rulesByCategory.ContainsKey(kv.Key))
            .Select(kv =>
            {
                var categoryRule = rulesByCategory[kv.Key];
                return categoryRule.CreateSuggestion(kv.Value) with { RuleId = categoryRule.Id, Kind = categoryRule.Kind };
            })
            .ToList();
    }
}
