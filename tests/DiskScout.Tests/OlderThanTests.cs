namespace DiskScout.Tests;

public class OlderThanTests
{
    private static readonly DateTime Now = new(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Old = new(2025, 1, 15, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Recent = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData("90d", 2026, 9, 9)]
    [InlineData("2w", 2026, 11, 24)]
    [InlineData("6m", 2026, 6, 8)]
    [InlineData("6M", 2026, 6, 8)]
    [InlineData("1y", 2025, 12, 8)]
    [InlineData(" 30d ", 2026, 11, 8)]
    public void TryParseCutoff_AcceptsDaysWeeksMonthsYears(string text, int year, int month, int day)
    {
        Assert.True(AgeParser.TryParseCutoff(text, Now, out var cutoff));
        Assert.Equal(new DateTime(year, month, day, 12, 0, 0, DateTimeKind.Utc), cutoff);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("90")]
    [InlineData("d")]
    [InlineData("0d")]
    [InlineData("-5d")]
    [InlineData("1.5d")]
    [InlineData("10x")]
    [InlineData("99999y")]
    public void TryParseCutoff_RejectsOtherText(string? text)
    {
        Assert.False(AgeParser.TryParseCutoff(text, Now, out _));
    }

    private static TreeNode Dir(string path, DateTime? written, params TreeNode[] children) => new()
    {
        Name = path[(path.LastIndexOf('/') + 1)..],
        FullPath = path,
        IsDirectory = true,
        OwnSize = 60_000_000,
        OwnNewestWrite = written,
        Children = [.. children],
    };

    [Fact]
    public void ComputeTotals_TakesTheNewestWriteFromBelow()
    {
        var file = new TreeNode { Name = "a.iso", FullPath = "/r/a/a.iso", OwnSize = 1, TotalSize = 1, OwnNewestWrite = Recent };
        var link = new TreeNode { Name = "link", FullPath = "/r/link", IsDirectory = true, IsSymlink = true, OwnNewestWrite = Now };
        var root = Dir("/r", Old, Dir("/r/a", null, file), Dir("/r/b", null), link);

        root.ComputeTotals();

        Assert.Equal(Recent, root.NewestWrite); // from the file two levels down; the link doesn't count
        Assert.Equal(Recent, file.NewestWrite);
        Assert.Null(root.Children[1].NewestWrite); // an empty folder has none
    }

    [Fact]
    public void NoteWrite_KeepsTheNewest()
    {
        var node = new TreeNode();

        node.NoteWrite(Recent);
        node.NoteWrite(Old);

        Assert.Equal(Recent, node.OwnNewestWrite);
    }

    [Fact]
    public void Analyze_OlderThan_KeepsOnlyStaleLocationsAndTheirSavings()
    {
        var root = Dir("/p", null,
            Dir("/p/old-app/node_modules", Old),
            Dir("/p/new-app/node_modules", Recent),
            Dir("/p/empty-app/node_modules", null));
        root.ComputeTotals();

        var result = new SpaceAnalyzer(filter: new WasterFilter(NotWrittenSince: Now.AddDays(-90))).Analyze(root);

        Assert.Equal(["/p/old-app/node_modules", "/p/empty-app/node_modules"], result.SpaceWasters.Select(w => w.Path).Order().Reverse());
        Assert.Equal(Old, result.SpaceWasters.Single(w => w.Path.StartsWith("/p/old")).NewestWrite);
        Assert.Equal(120_000_000, Assert.Single(result.Suggestions).PotentialSavings);
    }

    [Fact]
    public void Analyze_OlderThan_RecentWasterStillHidesWhatIsInside()
    {
        // A venv in use with an old __pycache__ inside: neither is listed.
        var venv = Dir("/p/.venv", Recent, Dir("/p/.venv/lib/__pycache__", Old));
        venv.Markers = FolderMarkers.PyVenvCfg;
        var root = Dir("/p", null, venv);
        root.ComputeTotals();

        var result = new SpaceAnalyzer(filter: new WasterFilter(NotWrittenSince: Now.AddDays(-90))).Analyze(root);

        Assert.Empty(result.SpaceWasters);
    }

    [Fact]
    public async Task Scan_RecordsNewestWriteOfFilesAndFolders()
    {
        var dir = Path.Combine(Path.GetTempPath(), "diskscout-age-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var sub = Path.Combine(dir, "sub");
            Directory.CreateDirectory(sub);
            var file = Path.Combine(sub, "a.txt");
            File.WriteAllText(file, "x");
            File.SetLastWriteTimeUtc(file, Old);
            Directory.SetLastWriteTimeUtc(sub, Old.AddDays(1));

            var root = await new Scanner(new ScanOptions()).ScanAsync(dir);

            var subNode = root.Children.Single(c => c.Name == "sub");
            Assert.Equal(Old.AddDays(1), subNode.NewestWrite);

            File.SetLastWriteTimeUtc(file, Recent);
            root = await new Scanner(new ScanOptions()).ScanAsync(dir);
            Assert.Equal(Recent, root.Children.Single(c => c.Name == "sub").NewestWrite);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void RenderSpaceWasters_WithOlderThan_ShowsTheCutoffAndEachLastWrite()
    {
        var output = new StringWriter();
        var renderer = new Renderer(new RenderOptions(NoColor: true, NotWrittenSince: Now.AddDays(-90)), TestIO.Redirected(output));

        renderer.RenderSpaceWasters([new SpaceWaster("node_modules", "/p/node_modules", 60_000_000, "deps") { NewestWrite = Old }]);

        Assert.Contains("with no writes since", output.ToString());
        Assert.Contains("(last write 2025-01-", output.ToString());
    }

    [Fact]
    public void RenderSpaceWasters_WithOlderThanAndNoMatch_SaysSo()
    {
        var output = new StringWriter();
        var renderer = new Renderer(new RenderOptions(NoColor: true, NotWrittenSince: Now.AddDays(-90)), TestIO.Redirected(output));

        renderer.RenderSpaceWasters([]);

        Assert.Contains("No space wasters with no writes since", output.ToString());
    }

    [Fact]
    public void RenderSpaceWasters_WithoutOlderThan_IsUnchanged()
    {
        var output = new StringWriter();
        var renderer = new Renderer(new RenderOptions(NoColor: true), TestIO.Redirected(output));

        renderer.RenderSpaceWasters([new SpaceWaster("node_modules", "/p/node_modules", 60_000_000, "deps") { NewestWrite = Old }]);

        Assert.Contains("  Space wasters found:", output.ToString());
        Assert.DoesNotContain("last write", output.ToString());
    }
}
