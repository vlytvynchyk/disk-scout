using System.Text.RegularExpressions;

namespace DiskScout.Insights;

/// <summary>Another clone of a repository that has a newer clone elsewhere in the scan.</summary>
public sealed record DuplicateClone(string Origin, string NewestClone);

/// <summary>What <see cref="RepoInspector"/> found, keyed by full path; rules match on it.</summary>
public sealed class RepoInsights
{
    public static RepoInsights None { get; } = new(new Dictionary<string, DuplicateClone>(), []);

    public RepoInsights(IReadOnlyDictionary<string, DuplicateClone> duplicates, IReadOnlyCollection<string> staleWorktrees)
    {
        Duplicates = new Dictionary<string, DuplicateClone>(duplicates, StringComparer.OrdinalIgnoreCase);
        StaleWorktrees = new HashSet<string>(staleWorktrees, StringComparer.OrdinalIgnoreCase);
        StaleWorktreeFolders = new HashSet<string>(
            staleWorktrees.Select(p => p[..Math.Max(0, p.LastIndexOfAny(['/', '\\']))]), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Repository folders that have a newer clone of the same origin, but not the newest clone.</summary>
    public IReadOnlyDictionary<string, DuplicateClone> Duplicates { get; }

    /// <summary>.git/worktrees/&lt;name&gt; folders whose worktree folder is gone.</summary>
    public IReadOnlySet<string> StaleWorktrees { get; }

    /// <summary>The .git/worktrees folders that hold stale entries.</summary>
    public IReadOnlySet<string> StaleWorktreeFolders { get; }
}

/// <summary>
/// Finds clones of the same repository and worktree entries whose folder is gone. Runs once after
/// the scan, before the rules, and is the only place that reads files during analysis: each
/// repository's .git/config and .git/worktrees/*/gitdir, nothing else. Rules then match on the result.
/// </summary>
public static class RepoInspector
{
    public static RepoInsights Inspect(TreeNode root) => Inspect(root, ReadFile, PathExists);

    /// <param name="readFile">Returns a file's text, or null when it can't be read.</param>
    /// <param name="exists">Whether a file or folder exists.</param>
    public static RepoInsights Inspect(TreeNode root, Func<string, string?> readFile, Func<string, bool> exists)
    {
        var clones = new List<(TreeNode Repo, string Origin)>();
        var stale = new List<string>();

        foreach (var (repo, gitDir) in Repositories(root))
        {
            if (readFile(Path.Combine(gitDir.FullPath, "config")) is { } config && OriginUrl(config) is { } url)
                clones.Add((repo, NormalizeUrl(url)));

            var worktrees = gitDir.Children.FirstOrDefault(c => c.IsDirectory && c.Name.Equals("worktrees", StringComparison.OrdinalIgnoreCase));
            foreach (var entry in worktrees?.Children.Where(c => c.IsDirectory) ?? [])
            {
                // git worktree lock keeps an entry on purpose (a worktree on a removable drive).
                if (exists(Path.Combine(entry.FullPath, "locked"))) continue;

                // The worktree's .git file; relative to the entry with worktree.useRelativePaths.
                var target = readFile(Path.Combine(entry.FullPath, "gitdir"))?.Trim();
                if (string.IsNullOrEmpty(target)) continue;
                if (!Path.IsPathRooted(target)) target = Path.GetFullPath(Path.Combine(entry.FullPath, target));
                if (!exists(target))
                    stale.Add(entry.FullPath);
            }
        }

        var duplicates = new Dictionary<string, DuplicateClone>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in clones.GroupBy(c => c.Origin).Where(g => g.Count() > 1))
        {
            var newest = group
                .OrderByDescending(c => c.Repo.NewestWrite ?? DateTime.MinValue)
                .ThenBy(c => c.Repo.FullPath, StringComparer.OrdinalIgnoreCase)
                .First().Repo;
            foreach (var (repo, origin) in group.Where(c => c.Repo != newest))
                duplicates[repo.FullPath] = new DuplicateClone(origin, newest.FullPath);
        }

        return new RepoInsights(duplicates, stale);
    }

    /// <summary>Folders with a .git folder (not a .git file: worktrees and submodules share their repository's).</summary>
    private static IEnumerable<(TreeNode Repo, TreeNode GitDir)> Repositories(TreeNode root)
    {
        var pending = new Stack<TreeNode>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (!node.IsDirectory || node.IsSymlink || node.AccessDenied) continue;

            foreach (var child in node.Children)
            {
                if (!child.IsDirectory) continue;
                if (child.Name.Equals(".git", StringComparison.OrdinalIgnoreCase))
                    yield return (node, child);
                else
                    pending.Push(child);
            }
        }
    }

    /// <summary>The url of [remote "origin"] in a .git/config.</summary>
    public static string? OriginUrl(string config)
    {
        var inOrigin = false;
        foreach (var raw in config.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('['))
            {
                inOrigin = Regex.IsMatch(line, @"^\[\s*remote\s+""origin""\s*\]$", RegexOptions.IgnoreCase);
                continue;
            }

            if (inOrigin && Regex.Match(line, @"^url\s*=\s*(.+)$", RegexOptions.IgnoreCase) is { Success: true } match)
                return match.Groups[1].Value.Trim().Trim('"');
        }
        return null;
    }

    /// <summary>
    /// One form for the ways to write the same remote: https://github.com/o/r.git, git@github.com:o/r
    /// and ssh://git@github.com/o/r all become github.com/o/r. SSH host aliases for several accounts
    /// (work.github.com, github.com-work) become the host they stand for.
    /// </summary>
    public static string NormalizeUrl(string url)
    {
        var text = url.Trim();

        string host, path;
        if (Regex.Match(text, @"^[a-z][a-z0-9+.-]*://(?:[^@/]+@)?(?<host>[^/:]+)(?::\d+)?(?<path>/.*)?$", RegexOptions.IgnoreCase) is { Success: true } uri)
        {
            host = uri.Groups["host"].Value;
            path = uri.Groups["path"].Value;
        }
        else if (Regex.Match(text, @"^(?:[^@/]+@)?(?<host>[^/:]{2,}):(?<path>.+)$") is { Success: true } scp)
        {
            host = scp.Groups["host"].Value;
            path = scp.Groups["path"].Value;
        }
        else
        {
            // A local path: another clone on this machine.
            return text.Replace('\\', '/').TrimEnd('/').ToLowerInvariant();
        }

        host = host.ToLowerInvariant();
        foreach (var known in (string[])["github.com", "gitlab.com", "bitbucket.org"])
        {
            if (host.Contains(known)) host = known;
        }

        path = path.Trim('/');
        if (path.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) path = path[..^4];
        return $"{host}/{path}".ToLowerInvariant();
    }

    private static string? ReadFile(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool PathExists(string path) => File.Exists(path) || Directory.Exists(path);
}
