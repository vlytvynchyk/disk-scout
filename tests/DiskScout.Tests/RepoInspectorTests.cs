using DiskScout.Insights;

namespace DiskScout.Tests;

public class RepoInspectorTests : IDisposable
{
    private const long MB = 1024 * 1024;
    private static readonly DateTime Old = new(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Recent = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "diskscout-repos-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    [Theory]
    [InlineData("https://github.com/Owner/Repo.git")]
    [InlineData("https://github.com/owner/repo")]
    [InlineData("https://user@github.com/owner/repo/")]
    [InlineData("git@github.com:owner/repo.git")]
    [InlineData("ssh://git@github.com:22/owner/repo.git")]
    [InlineData("git@work.github.com:owner/repo.git")] // SSH alias for a second account
    [InlineData("git@github.com-work:owner/repo.git")]
    public void NormalizeUrl_GivesOneFormForTheSameRemote(string url)
    {
        Assert.Equal("github.com/owner/repo", RepoInspector.NormalizeUrl(url));
    }

    [Theory]
    [InlineData("https://github.com/owner/repo", "https://github.com/owner/repo-fork")]
    [InlineData("https://github.com/owner/repo", "https://github.com/other/repo")]
    [InlineData("https://github.com/owner/repo", "https://gitlab.com/owner/repo")]
    public void NormalizeUrl_KeepsDifferentRemotesApart(string a, string b)
    {
        Assert.NotEqual(RepoInspector.NormalizeUrl(a), RepoInspector.NormalizeUrl(b));
    }

    [Fact]
    public void NormalizeUrl_KeepsLocalPathsAsPaths()
    {
        Assert.Equal("d:/src/repo", RepoInspector.NormalizeUrl(@"D:\src\repo\"));
    }

    [Fact]
    public void OriginUrl_ReadsOnlyTheOriginRemote()
    {
        const string config = """
            [core]
            	repositoryformatversion = 0
            [remote "upstream"]
            	url = https://github.com/upstream/repo.git
            	fetch = +refs/heads/*:refs/remotes/upstream/*
            [remote "origin"]
            	url = git@github.com:me/repo.git
            	fetch = +refs/heads/*:refs/remotes/origin/*
            [branch "main"]
            	remote = origin
            """;

        Assert.Equal("git@github.com:me/repo.git", RepoInspector.OriginUrl(config));
        Assert.Null(RepoInspector.OriginUrl("[core]\n\tbare = false\n"));
    }

    [Fact]
    public void Inspect_ReportsOlderClonesOfTheSameOrigin_NotTheNewest()
    {
        var root = Dir("/src", null,
            Repo("/src/viewer", Recent, 100 * MB),
            Repo("/src/viewer-prerelease", Old, 300 * MB),
            Repo("/src/net-dev", Old, 200 * MB),
            Repo("/src/other", Old, 50 * MB));
        var files = new Dictionary<string, string>
        {
            ["/src/viewer/.git/config"] = Origin("https://github.com/acme/viewer.git"),
            ["/src/viewer-prerelease/.git/config"] = Origin("git@github.com:acme/viewer.git"),
            ["/src/net-dev/.git/config"] = Origin("git@work.github.com:acme/Viewer"),
            ["/src/other/.git/config"] = Origin("https://github.com/acme/other.git"),
        };

        var insights = Inspect(root, files);

        Assert.Equal(["/src/net-dev", "/src/viewer-prerelease"], insights.Duplicates.Keys.Order(StringComparer.Ordinal));
        Assert.All(insights.Duplicates.Values, d => Assert.Equal("/src/viewer", d.NewestClone));
        Assert.Equal("github.com/acme/viewer", insights.Duplicates["/src/net-dev"].Origin);
    }

    [Fact]
    public void Inspect_IgnoresWorktreeCheckoutsAndReposWithoutOrigin()
    {
        var worktree = Dir("/src/viewer-feature", Old);
        worktree.Markers = FolderMarkers.GitFile; // a .git file, not a folder
        var root = Dir("/src", null,
            Repo("/src/viewer", Recent, 100 * MB),
            worktree,
            Repo("/src/scratch", Old, 10 * MB),
            Repo("/src/scratch-copy", Old, 10 * MB));
        var files = new Dictionary<string, string>
        {
            ["/src/viewer/.git/config"] = Origin("https://github.com/acme/viewer.git"),
            ["/src/scratch/.git/config"] = "[core]\n",
            ["/src/scratch-copy/.git/config"] = "[core]\n",
        };

        Assert.Empty(Inspect(root, files).Duplicates);
    }

    [Fact]
    public void Inspect_FindsWorktreeEntriesWhoseFolderIsGone()
    {
        var repo = Repo("/src/viewer", Recent, 100 * MB);
        var worktrees = Dir("/src/viewer/.git/worktrees", Recent,
            Dir("/src/viewer/.git/worktrees/gone", Old),
            Dir("/src/viewer/.git/worktrees/live", Old),
            Dir("/src/viewer/.git/worktrees/locked", Old));
        repo.Children.Single(c => c.Name == ".git").Children.Add(worktrees);
        var files = new Dictionary<string, string>
        {
            ["/src/viewer/.git/worktrees/gone/gitdir"] = "/src/viewer-gone/.git\n",
            ["/src/viewer/.git/worktrees/live/gitdir"] = "/src/viewer-live/.git\n",
            ["/src/viewer/.git/worktrees/locked/gitdir"] = "/mnt/usb/viewer/.git\n",
            ["/src/viewer/.git/worktrees/locked/locked"] = "on a USB drive",
            ["/src/viewer-live/.git"] = "gitdir: /src/viewer/.git/worktrees/live",
        };

        var insights = Inspect(Dir("/src", null, repo), files);

        Assert.Equal(["/src/viewer/.git/worktrees/gone"], insights.StaleWorktrees);
        Assert.Equal(["/src/viewer/.git/worktrees"], insights.StaleWorktreeFolders);
    }

    [Fact]
    public void Analyze_DuplicateClone_ClaimsTheWholeClone()
    {
        var older = Repo("/src/viewer-old", Old, 300 * MB, Dir("/src/viewer-old/node_modules", Old, size: 500 * MB));
        var root = Dir("/src", null, Repo("/src/viewer", Recent, 100 * MB), older);
        var files = new Dictionary<string, string>
        {
            ["/src/viewer/.git/config"] = Origin("https://github.com/acme/viewer.git"),
            ["/src/viewer-old/.git/config"] = Origin("https://github.com/acme/viewer.git"),
        };
        root.ComputeTotals();

        var rules = SpaceAnalyzer.CreateDefaultRules(new NoEnvironment(), Inspect(root, files));
        var result = new SpaceAnalyzer(rules: rules).Analyze(root);

        var clone = Assert.Single(result.SpaceWasters, w => w.Category == "Duplicate Clones");
        Assert.Equal("/src/viewer-old", clone.Path);
        Assert.Equal(older.TotalSize, clone.Size);
        Assert.Equal(WasterKind.Review, clone.Kind);
        Assert.Contains("/src/viewer", clone.Description);
        // Its node_modules and .git are part of the clone, not reported again.
        Assert.DoesNotContain(result.SpaceWasters, w => w.Path.StartsWith("/src/viewer-old/"));
        // The newest clone's .git is still reported as usual.
        Assert.Contains(result.SpaceWasters, w => w.Path == "/src/viewer/.git");
        var suggestion = Assert.Single(result.Suggestions, s => s.Category == "Duplicate Clones");
        Assert.Contains("log --branches --not --remotes", suggestion.Command);
        Assert.Contains("stash list", suggestion.Command);
    }

    [Fact]
    public void Analyze_SmallDuplicateClones_AreLeftToTheOtherRules()
    {
        var root = Dir("/src", null,
            Repo("/src/viewer", Recent, 100 * MB),
            Repo("/src/viewer-old", Old, 10 * MB, Dir("/src/viewer-old/node_modules", Old, size: 20 * MB)));
        var files = new Dictionary<string, string>
        {
            ["/src/viewer/.git/config"] = Origin("https://github.com/acme/viewer.git"),
            ["/src/viewer-old/.git/config"] = Origin("https://github.com/acme/viewer.git"),
        };

        var insights = Inspect(root, files);
        var result = new SpaceAnalyzer(rules: SpaceAnalyzer.CreateDefaultRules(new NoEnvironment(), insights)).Analyze(root);

        Assert.Contains("/src/viewer-old", insights.Duplicates.Keys); // found, but not worth a line
        Assert.DoesNotContain(result.SpaceWasters, w => w.Category == "Duplicate Clones");
        Assert.Contains(result.SpaceWasters, w => w.Path == "/src/viewer-old/node_modules");
    }

    [Fact]
    public void Analyze_StaleWorktree_IsCarvedOutOfGitAndSuggestedWhateverItsSize()
    {
        var repo = Repo("/src/viewer", Recent, 100 * MB);
        repo.Children.Single(c => c.Name == ".git").Children.Add(
            Dir("/src/viewer/.git/worktrees", Old, Dir("/src/viewer/.git/worktrees/gone", Old, size: 2 * MB)));
        var root = Dir("/src", null, repo);
        root.ComputeTotals();
        var files = new Dictionary<string, string> { ["/src/viewer/.git/worktrees/gone/gitdir"] = "/src/gone/.git" };

        var rules = SpaceAnalyzer.CreateDefaultRules(new NoEnvironment(), Inspect(root, files));
        var result = new SpaceAnalyzer(rules: rules).Analyze(root);

        var stale = Assert.Single(result.SpaceWasters, w => w.Category == "Stale Worktree Entries");
        Assert.Equal("/src/viewer/.git/worktrees/gone", stale.Path);
        Assert.Equal(WasterKind.Info, stale.Kind);
        Assert.Equal(100 * MB, Assert.Single(result.SpaceWasters, w => w.Category == "Git Repositories").Size);
        Assert.Contains("git worktree prune -v", Assert.Single(result.Suggestions, s => s.Category == "Stale Worktree Entries").Command);
    }

    [Fact]
    public async Task ScanRunner_FindsDuplicateClonesOnDisk()
    {
        WriteRepo("viewer", "https://github.com/acme/viewer.git");
        WriteRepo("viewer-old", "git@github.com:acme/viewer.git");
        WriteRepo("other", "https://github.com/acme/other.git");
        foreach (var path in Directory.EnumerateFileSystemEntries(Path.Combine(_dir, "viewer-old"), "*", SearchOption.AllDirectories).Prepend(Path.Combine(_dir, "viewer-old")))
        {
            if (File.Exists(path)) File.SetLastWriteTimeUtc(path, Old);
            else Directory.SetLastWriteTimeUtc(path, Old);
        }

        var report = await ScanRunner.RunAsync(_dir, new ScanSettings());

        var clone = Assert.Single(report.Analysis.SpaceWasters, w => w.Category == "Duplicate Clones");
        Assert.Equal(Path.Combine(_dir, "viewer-old"), clone.Path);
        Assert.Contains(Path.Combine(_dir, "viewer"), clone.Description);
    }

    private void WriteRepo(string name, string origin)
    {
        var git = Path.Combine(_dir, name, ".git");
        Directory.CreateDirectory(git);
        File.WriteAllText(Path.Combine(git, "config"), Origin(origin));
        // 60 MB, over the duplicate-clone minimum (logical size; the file system fills it lazily).
        using var data = File.Create(Path.Combine(_dir, name, "data.bin"));
        data.SetLength(60 * MB);
    }

    private static string Origin(string url) => $"[remote \"origin\"]\n\turl = {url}\n";

    private static RepoInsights Inspect(TreeNode root, Dictionary<string, string> files)
    {
        static string Key(string path) => path.Replace('\\', '/');
        var byPath = files.ToDictionary(kv => Key(kv.Key), kv => kv.Value);
        root.ComputeTotals(); // as after a scan: newest writes passed up the tree
        return RepoInspector.Inspect(root,
            path => byPath.GetValueOrDefault(Key(path)),
            path => byPath.ContainsKey(Key(path)) || byPath.Keys.Any(k => k.StartsWith(Key(path) + "/")));
    }

    private static TreeNode Repo(string path, DateTime written, long size, params TreeNode[] children) =>
        Dir(path, written, [Dir($"{path}/.git", written, size: size), .. children]);

    private static TreeNode Dir(string path, DateTime? written, params TreeNode[] children) => Dir(path, written, 0, children);

    private static TreeNode Dir(string path, DateTime? written, long size, params TreeNode[] children)
    {
        var node = new TreeNode
        {
            Name = path.TrimEnd('/').Split('/')[^1],
            FullPath = path,
            IsDirectory = true,
            OwnSize = size,
            Children = [.. children],
        };
        if (written is DateTime time) node.NoteWrite(time);
        return node;
    }

    private sealed class NoEnvironment : IEnvironmentReader
    {
        public string? Get(string name) => null;
    }
}
