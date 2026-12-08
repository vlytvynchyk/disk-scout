using DiskScout.Mcp;
using ModelContextProtocol;

namespace DiskScout.Tests;

public class McpToolsTests : IDisposable
{
    private const long MB = 1024 * 1024;
    private const long GB = 1024 * MB;
    private static readonly DateTime Old = new(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Recent = DateTime.UtcNow.AddDays(-1);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "diskscout-mcp-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    // C:/work
    //   app/node_modules  500 MB, last written long ago
    //   app/src            10 MB
    //   .npm              200 MB, written yesterday
    //   link                     a junction
    //   locked                   access denied
    private static TreeNode Work()
    {
        var root = Dir("C:/work", 0, Recent,
            Dir("C:/work/app", 0, Recent,
                Dir("C:/work/app/node_modules", 500 * MB, Old, Dir("C:/work/app/node_modules/pkg", 0, Old)),
                Dir("C:/work/app/src", 10 * MB, Recent)),
            Dir("C:/work/.npm", 200 * MB, Recent),
            Dir("C:/work/link", 0, null),
            Dir("C:/work/locked", 0, null));
        root.Children.Single(c => c.Name == "link").IsSymlink = true;
        root.Children.Single(c => c.Name == "locked").AccessDenied = true;
        return root;
    }

    [Fact]
    public async Task Scan_SmallFolder_ComesBackCompleteWithASummary()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "node_modules", "pkg"));
        File.WriteAllBytes(Path.Combine(_dir, "node_modules", "pkg", "index.js"), new byte[3000]);
        var tools = new DiskScoutTools(new ScanStore());

        var status = await tools.Scan(_dir);

        Assert.Equal("complete", status.Status);
        Assert.Equal(3000, status.Summary!.TotalSize);
        var category = Assert.Single(status.Summary.Categories);
        Assert.Equal("node-modules", category.RuleId);
        Assert.Equal(3000, status.Summary.Totals.Reclaimable);
    }

    [Fact]
    public async Task Scan_LongScan_ReturnsRunningThenScanStatusGivesTheSummary()
    {
        Directory.CreateDirectory(_dir);
        var gate = new TaskCompletionSource();
        var store = new ScanStore(async (path, settings, ct, progress) =>
        {
            progress(42, path);
            await gate.Task;
            return Report(Work(), settings);
        });
        var tools = new DiskScoutTools(store, scanWait: TimeSpan.FromMilliseconds(50));

        var running = await tools.Scan(_dir);

        Assert.Equal("running", running.Status);
        Assert.Equal(42, running.DirectoriesScanned);
        Assert.Null(running.Summary);

        gate.SetResult();
        await store.Get(running.ScanId)!.Completion;
        var done = tools.GetScanStatus(running.ScanId);
        Assert.Equal("complete", done.Status);
        Assert.Equal(710 * MB, done.Summary!.TotalSize);
    }

    [Fact]
    public async Task Scan_RejectsRelativeAndMissingPaths()
    {
        var tools = new DiskScoutTools(new ScanStore());

        await Assert.ThrowsAsync<McpException>(() => tools.Scan("relative/dir"));
        await Assert.ThrowsAsync<McpException>(() => tools.Scan(Path.Combine(_dir, "missing")));
    }

    [Fact]
    public void Summary_ListsOnlyTheFirstUnreadableFolders()
    {
        var report = Report(Work(), new ScanSettings());
        var unreadable = Enumerable.Range(0, 25).Select(i => $"C:/work/locked/{i:D2}").ToList();
        var store = new ScanStore();
        store.Add(report with { Coverage = report.Coverage with { UnreadableFolders = unreadable } });

        var coverage = new DiskScoutTools(store).GetScanStatus().Summary!.Coverage!;

        Assert.Equal(25, coverage.UnreadableCount);
        Assert.Equal(unreadable.Take(DiskScoutTools.SummaryUnreadableFolders), coverage.Unreadable);
    }

    [Fact]
    public void Children_ListsTheSubtreeFromMemory()
    {
        var tools = ToolsWith(Work());

        // Either slash works; on Windows, so does another case.
        var app = tools.Children(OperatingSystem.IsWindows() ? @"C:\Work\App" : @"C:\work\app", levels: 1, minSize: "1MB");

        Assert.Equal("C:/work/app", app.Path);
        Assert.Equal(["node_modules", "src"], app.Children!.Select(c => c.Name));
    }

    [Fact]
    public void Children_ExplainsWhatIsWrong()
    {
        var tools = ToolsWith(Work());

        Assert.Contains("call scan", Assert.Throws<McpException>(() => tools.Children("D:/other")).Message);
        // Inside the scanned folder, but not in its tree: no new scan needed.
        var missing = Assert.Throws<McpException>(() => tools.Explain("C:/work/app/readme.md")).Message;
        Assert.StartsWith("'C:", missing);
        Assert.Contains("is not in scan scan-1 of C:/work", missing);
        Assert.Contains("under 100 MB", missing);
        Assert.DoesNotContain("call scan", missing);
        Assert.Throws<McpException>(() => tools.Children("C:/work", levels: 0));
        Assert.Throws<McpException>(() => tools.Children("C:/work", minSize: "10XB"));
        Assert.Throws<McpException>(() => tools.Children("work"));
    }

    [Fact]
    public void Wasters_FiltersByCategoryKindAndAge()
    {
        var tools = ToolsWith(Work());

        var all = tools.Wasters();
        Assert.Equal(2, all.Total);
        Assert.Equal(["node-modules", "npm-cache"], all.Wasters.Select(w => w.RuleId));
        Assert.Equal(2, all.Suggestions.Count);

        var npm = tools.Wasters(category: "npm-cache");
        Assert.Equal("C:/work/.npm", Assert.Single(npm.Wasters).Path);
        Assert.Equal("npm-cache", Assert.Single(npm.Suggestions).RuleId);

        Assert.Equal("node-modules", Assert.Single(tools.Wasters(olderThan: "3m").Wasters).RuleId);
        Assert.Empty(tools.Wasters(kind: "info").Wasters);
        Assert.Single(tools.Wasters(limit: 1).Wasters);
        Assert.Equal(2, tools.Wasters(limit: 1).Total);
    }

    [Fact]
    public void Wasters_RejectsUnknownFilters()
    {
        var tools = ToolsWith(Work());

        Assert.Contains("nuget-packages", Assert.Throws<McpException>(() => tools.Wasters(category: "nuget")).Message);
        Assert.Throws<McpException>(() => tools.Wasters(kind: "safe"));
        Assert.Throws<McpException>(() => tools.Wasters(olderThan: "soon"));
    }

    [Fact]
    public void Explain_SaysWhichRuleClaimsAPath()
    {
        var tools = ToolsWith(Work());

        var modules = tools.Explain("C:/work/app/node_modules");
        Assert.Equal("node-modules", modules.Match!.RuleId);
        Assert.StartsWith("Reported as node_modules", modules.Note);
        Assert.NotNull(modules.Match.Suggestion);

        var inside = tools.Explain("C:/work/app/node_modules/pkg");
        Assert.Equal("C:/work/app/node_modules", inside.Match!.Path);
        Assert.StartsWith("Inside C:/work/app/node_modules", inside.Note);

        var app = tools.Explain("C:/work/app");
        Assert.Null(app.Match);
        Assert.Equal("node-modules", Assert.Single(app.WastersInside).RuleId);
        Assert.StartsWith("No rule matches this folder itself", app.Note);

        Assert.True(tools.Explain("C:/work/link").Link);
        Assert.Contains("not followed", tools.Explain("C:/work/link").Note);
        Assert.Contains("access denied", tools.Explain("C:/work/locked").Note);
    }

    [Fact]
    public async Task Rescan_ReplacesTheFolderAndReportsTheChange()
    {
        var store = new ScanStore();
        var entry = store.Add(Report(Work(), new ScanSettings()));
        var tools = new DiskScoutTools(store,
            scanFolder: (path, depth, exclude, ct) =>
                Task.FromResult(Dir(path, 0, Recent, Dir($"{path}/src", 10 * MB, Recent))), // node_modules deleted
            captureDrive: _ => new DriveSnapshot("C:\\", "NTFS", 100 * GB, 10 * GB + 500 * MB));

        var result = await tools.Rescan("C:/work/app");

        Assert.Equal(510 * MB, result.SizeBefore);
        Assert.Equal(10 * MB, result.SizeAfter);
        Assert.Equal(-500 * MB, result.SizeChange);
        Assert.Equal(500 * MB, result.Drive!.FreeChange);
        // The scan in memory is updated: totals, tree and space wasters.
        Assert.Equal(210 * MB, entry.Report!.Root.TotalSize);
        Assert.Equal(["src"], tools.Children("C:/work/app").Children!.Select(c => c.Name));
        Assert.Equal(["npm-cache"], tools.Wasters().Wasters.Select(w => w.RuleId));
    }

    [Fact]
    public async Task Rescan_OfTheScannedPath_ReplacesTheWholeTree()
    {
        var store = new ScanStore();
        var entry = store.Add(Report(Work(), new ScanSettings()));
        var tools = new DiskScoutTools(store,
            scanFolder: (path, depth, exclude, ct) => Task.FromResult(Dir(path, 1 * MB, Recent)),
            captureDrive: _ => null);

        var result = await tools.Rescan("C:/work");

        Assert.Equal(1 * MB, result.SizeAfter);
        Assert.Null(result.Drive);
        Assert.Equal(1 * MB, entry.Report!.Root.TotalSize);
        Assert.Empty(tools.Wasters().Wasters);
    }

    [Fact]
    public void RelocationPlan_GivesTheStepsForCategoriesThatCanMove()
    {
        var tools = ToolsWith(Work());
        var target = OperatingSystem.IsWindows() ? @"D:\packages" : "/mnt/packages";

        var step = Assert.Single(tools.RelocationPlan(target)); // node_modules can't move
        Assert.Equal("npm-cache", step.RuleId);
        Assert.Equal(["C:/work/.npm"], step.Paths);
        Assert.Contains("npm_config_cache", step.Steps);

        Assert.Throws<McpException>(() => tools.RelocationPlan("packages"));
    }

    [Fact]
    public void Tools_WithoutAScan_SayToScanFirst()
    {
        var tools = new DiskScoutTools(new ScanStore());

        Assert.Contains("call scan", Assert.Throws<McpException>(() => tools.Wasters()).Message);
        Assert.Contains("call scan", Assert.Throws<McpException>(() => tools.GetScanStatus()).Message);
    }

    [Fact]
    public void Store_KeepsTheNewestScansOnly()
    {
        var store = new ScanStore(capacity: 3);
        var ids = Enumerable.Range(0, 5).Select(_ => store.Add(Report(Work(), new ScanSettings())).Id).ToList();

        Assert.Equal(ids.AsEnumerable().Reverse().Take(3), store.Entries.Select(e => e.Id));
        Assert.Equal(ids[^1], store.Get(null)!.Id);
        Assert.Null(store.Get(ids[0]));
    }

    [Fact]
    public async Task Store_HandlesScansStartedAtOnce()
    {
        var store = new ScanStore((path, settings, ct, progress) => Task.FromResult(Report(Work(), settings)), capacity: 4);

        var entries = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => store.Start("C:/work", new ScanSettings()))));
        await Task.WhenAll(entries.Select(e => e.Completion));

        Assert.Equal(20, entries.Select(e => e.Id).Distinct().Count());
        Assert.Equal(4, store.Entries.Count);
        Assert.All(store.Entries, e => Assert.NotNull(e.Report));
    }

    [Fact]
    public void Server_OffersTheSevenToolsAsReadOnly()
    {
        var tools = McpServerHost.CreateTools(new DiskScoutTools(new ScanStore()));

        Assert.Equal(
            ["children", "explain", "relocation_plan", "rescan", "scan", "scan_status", "wasters"],
            tools.Select(t => t.ProtocolTool.Name).Order(StringComparer.Ordinal));
        Assert.All(tools, t =>
        {
            Assert.True(t.ProtocolTool.Annotations?.ReadOnlyHint);
            Assert.False(t.ProtocolTool.Annotations?.DestructiveHint);
            Assert.False(string.IsNullOrWhiteSpace(t.ProtocolTool.Description));
        });
        // Parameters are camelCase, like the JSON report; the CancellationToken isn't one.
        var scan = tools.Single(t => t.ProtocolTool.Name == "scan").ProtocolTool.InputSchema;
        Assert.Equal(["depth", "exclude", "path"],
            scan.GetProperty("properties").EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ToolResults_WriteTextAsItIs()
    {
        var name = "Відео 'a' <b> & c";

        var json = System.Text.Json.JsonSerializer.Serialize(new ExplainMatch("Docker", "docker", WasterKind.Info, $"C:/x/{name}", 1, "can't", null),
            McpServerHost.ToolJsonOptions);

        Assert.Contains(name, json);
        Assert.Contains("can't", json);
        Assert.Contains("\"kind\": \"info\"", json); // still the report's style
    }

    [Theory]
    [InlineData("C:/work/app/src", "C:/work/app/src")]
    [InlineData("C:/work/app/src/", "C:/work/app/src")]
    [InlineData("C:/work", "C:/work")]
    [InlineData("C:/work/nope", null)]
    [InlineData("C:/workshop", null)]
    public void TreePaths_FindsNodesByPath(string path, string? expected)
    {
        var root = Work();
        root.ComputeTotals();

        Assert.Equal(expected, TreePaths.Find(root, path)?.FullPath);
    }

    private static DiskScoutTools ToolsWith(TreeNode root)
    {
        var store = new ScanStore();
        store.Add(Report(root, new ScanSettings()));
        return new DiskScoutTools(store, captureDrive: _ => null);
    }

    private static ScanReport Report(TreeNode root, ScanSettings settings)
    {
        root.ComputeTotals();
        var drive = new DriveSnapshot("C:\\", "NTFS", 100 * GB, 10 * GB);
        return new ScanReport(root.FullPath, settings, root, ScanRunner.Analyze(root, settings), drive,
            Coverage.Compute(root.TotalSize, [], drive, isDriveRoot: false, elevated: false),
            DateTimeOffset.Now, TimeSpan.FromSeconds(1), root.DirectoryCount + 1, Complete: true);
    }

    private static TreeNode Dir(string path, long size, DateTime? written, params TreeNode[] children)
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
}
