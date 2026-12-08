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

    /// <summary>With --move-to: the steps that move the locations instead (<see cref="Rules.Relocation"/>).</summary>
    public string? Relocate { get; init; }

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

    /// <summary>The rules for this machine: package caches are also found where its environment variables moved them.</summary>
    public static IReadOnlyList<ISpaceWasterRule> DefaultRules { get; } = CreateDefaultRules(SystemEnvironment.Instance);

    /// <summary>
    /// The rules in the order they are tried. The environment only adds exact folders that
    /// variables moved caches to (NUGET_PACKAGES, npm_config_cache, ...); path tails still find
    /// every cache in its default place.
    /// </summary>
    /// <param name="repos">
    /// Duplicate clones and stale worktree entries that <see cref="Insights.RepoInspector"/> found
    /// in this tree; without it, those rules match nothing.
    /// </param>
    public static IReadOnlyList<ISpaceWasterRule> CreateDefaultRules(IEnvironmentReader environment, Insights.RepoInsights? repos = null) =>
    [
        // First: a whole clone, so its .git, node_modules and build output aren't reported again.
        new DuplicateCloneRule(repos ?? Insights.RepoInsights.None),
        new NodeModulesRule(),
        new GitRepositoryRule(repos),
        new StaleWorktreeRule(repos ?? Insights.RepoInsights.None),
        new DotNetBuildOutputRule(),
        new NuGetPackagesRule(environment),
        new NuGetHttpCacheRule(environment),
        new PythonCacheRule(),
        new PythonVenvRule(),
        new RustBuildOutputRule(),
        .. ProjectBuildOutputRule.All,
        new BrowserCacheRule(),
        new RecycleBinRule(),
        new TempFilesRule(),
        new ClaudeCodeDataRule(),
        new DockerRule(),
        new WslRule(),
        new AppDiskImageRule(),
        new VirtualDiskRule(),
        new HibernationFileRule(),
        new WindowsUpgradeRule(),
        new CrashDumpRule(),
        new VisualStudioCacheRule(),
        .. PackageCacheRule.All.Select(rule => rule.ForEnvironment(environment)),
        .. ToolchainRule.All,
        // Last: any cache its tool tagged, once no specific rule has claimed it.
        new TaggedCacheRule(),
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
        // The matching rule can carve children out (IsCarvedOut): they stay unclaimed, are checked
        // on their own, and their size is not part of the match.
        HashSet<TreeNode>? carvedOut = null;
        if (!claimed && FindRule(node, _directoryRules) is { } rule)
        {
            claimed = true;
            carvedOut = node.Children.Where(rule.IsCarvedOut).ToHashSet(); // TreeNode compares by reference
            ReportMatch(rule, node, carvedOut);
        }

        foreach (var child in node.Children)
        {
            if (!child.IsDirectory)
                VisitFile(child, claimed && carvedOut?.Contains(child) != true);
        }

        foreach (var child in node.Children)
        {
            if (child.IsDirectory)
                WalkTree(child, claimed && carvedOut?.Contains(child) != true);
        }
    }

    private void VisitFile(TreeNode file, bool claimed)
    {
        TrackLargeFile(file);

        if (!claimed && FindRule(file, _fileRules) is { } rule)
            ReportMatch(rule, file, carvedOut: null);
    }

    /// <summary>The first rule that matches (one category per node).</summary>
    private static ISpaceWasterRule? FindRule(TreeNode node, ISpaceWasterRule[] rules)
    {
        foreach (var rule in rules)
        {
            if (rule.Matches(node))
                return rule;
        }
        return null;
    }

    /// <summary>
    /// Reports a match, less its carved-out children, unless the filter leaves it out. The node is
    /// claimed either way: what the filter leaves out still hides what is inside it.
    /// </summary>
    private void ReportMatch(ISpaceWasterRule rule, TreeNode node, HashSet<TreeNode>? carvedOut)
    {
        var size = node.TotalSize;
        var newestWrite = node.NewestWrite;

        if (carvedOut is { Count: > 0 })
        {
            size -= carvedOut.Where(c => !c.IsSymlink).Sum(c => c.TotalSize);
            newestWrite = node.OwnNewestWrite;
            foreach (var child in node.Children)
            {
                if (child.IsSymlink || carvedOut.Contains(child)) continue;
                if (child.NewestWrite is DateTime written && (newestWrite == null || written > newestWrite))
                    newestWrite = written;
            }

            if (size <= 0) return; // nothing left once the carve-outs are taken away
        }

        if (!_filter.Includes(rule, newestWrite)) return;

        _wasters.Add(new SpaceWaster(rule.Category, node.FullPath, size, rule.GetDescription(node))
        {
            RuleId = rule.Id,
            Kind = rule.Kind,
            NewestWrite = newestWrite,
        });

        _categoryTotals[rule.Category] = _categoryTotals.GetValueOrDefault(rule.Category) + size;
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
            .Where(kv => rulesByCategory.TryGetValue(kv.Key, out var rule) && kv.Value >= rule.MinimumSuggestionSize)
            .OrderByDescending(kv => kv.Value)
            .Select(kv =>
            {
                var categoryRule = rulesByCategory[kv.Key];
                return categoryRule.CreateSuggestion(kv.Value) with { RuleId = categoryRule.Id, Kind = categoryRule.Kind };
            })
            .ToList();
    }
}
