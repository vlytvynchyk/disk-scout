using System.Text.Json;
using DiskScout.Report;

namespace DiskScout.Tests;

public class ComparisonTests
{
    private const long MB = 1024 * 1024;

    private static TreeNode Dir(string path, long size, params TreeNode[] children) => new()
    {
        Name = path[(path.LastIndexOf('/') + 1)..],
        FullPath = path,
        IsDirectory = true,
        OwnSize = size,
        Children = [.. children],
    };

    private static TreeNode File(string path, long size) => new()
    {
        Name = path[(path.LastIndexOf('/') + 1)..],
        FullPath = path,
        OwnSize = size,
        TotalSize = size,
    };

    private static ScanReport Report(TreeNode root, long freeBytes, string driveName = "D:/")
    {
        root.ComputeTotals();
        root.SortBySize();
        var analysis = new SpaceAnalyzer().Analyze(root);
        var coverage = new CoverageReport(root.TotalSize, null, null, [], Elevated: false);
        return new ScanReport(root.FullPath, new ScanSettings(), root, analysis,
            new DriveSnapshot(driveName, "NTFS", 1000 * 1024 * MB, freeBytes), coverage,
            new DateTimeOffset(2026, 12, 7, 14, 2, 0, TimeSpan.Zero), TimeSpan.FromSeconds(1), 10, Complete: true);
    }

    /// <summary>Saves a report the way --output does and reads it back, as --compare will.</summary>
    private static JsonReport SaveAndLoad(ScanReport report)
    {
        using var writer = new StringWriter();
        Exporter.Export(ExportFormat.Json, writer, report);
        return JsonSerializer.Deserialize<JsonReport>(writer.ToString(), Exporter.JsonOptions)!;
    }

    private static TreeNode BeforeTree() =>
        Dir("/w", 0,
            Dir("/w/tmp", 0, File("/w/tmp/big.bin", 150 * MB)),
            Dir("/w/app", 0, Dir("/w/app/node_modules", 300 * MB)),
            Dir("/w/docs", 20 * MB));

    [Fact]
    public void Build_FindsDeletedGrownAndNewEntries()
    {
        var before = SaveAndLoad(Report(BeforeTree(), freeBytes: 500 * MB));
        var after = Report(
            Dir("/w", 0,
                Dir("/w/tmp", 0),
                Dir("/w/docs", 25 * MB),
                Dir("/w/videos", 40 * MB)),
            freeBytes: 925 * MB);

        var comparison = ReportComparer.Build(before, after, minimumChange: MB);

        Assert.Equal(470 * MB, comparison.TotalBefore);
        Assert.Equal(65 * MB, comparison.TotalAfter);
        Assert.Equal(425 * MB, comparison.Drive!.Change);

        var changes = comparison.BiggestChanges();
        Assert.Equal("/w/app", changes[0].Path); // biggest first
        Assert.Equal(ChangeStatus.Deleted, changes[0].Status);
        Assert.Equal(-300 * MB, changes[0].Change);

        var big = Assert.Single(changes, c => c.Name == "big.bin");
        Assert.Equal(ChangeStatus.Deleted, big.Status);
        Assert.Equal(-150 * MB, big.Change);

        var videos = Assert.Single(changes, c => c.Name == "videos");
        Assert.Equal(ChangeStatus.New, videos.Status);
        Assert.Equal(40 * MB, videos.Change);

        Assert.Equal(5 * MB, Assert.Single(changes, c => c.Name == "docs").Change);
    }

    [Fact]
    public void Build_LeavesOutChangesUnderTheMinimum()
    {
        var before = SaveAndLoad(Report(BeforeTree(), freeBytes: 500 * MB));
        var tree = BeforeTree();
        tree.Children.Single(c => c.Name == "docs").OwnSize += 100; // 100 bytes
        var after = Report(tree, freeBytes: 500 * MB);

        var comparison = ReportComparer.Build(before, after, minimumChange: MB);

        Assert.Empty(comparison.BiggestChanges());
        Assert.Equal(100, comparison.TotalChange);
    }

    [Fact]
    public void Build_CategoryChanges()
    {
        var before = SaveAndLoad(Report(BeforeTree(), freeBytes: 500 * MB));
        var after = Report(Dir("/w", 0, Dir("/w/docs", 20 * MB)), freeBytes: 800 * MB);

        var comparison = ReportComparer.Build(before, after, minimumChange: MB);

        var category = Assert.Single(comparison.Categories);
        Assert.Equal("node_modules", category.Category);
        Assert.Equal("node-modules", category.RuleId);
        Assert.Equal(-300 * MB, category.Change);
        Assert.Equal((1, 0), (category.LocationsBefore, category.LocationsAfter));
    }

    [Fact]
    public void Build_OtherDrive_HasNoDriveChange()
    {
        var before = SaveAndLoad(Report(BeforeTree(), freeBytes: 500 * MB, driveName: "C:/"));
        var after = Report(BeforeTree(), freeBytes: 900 * MB, driveName: "D:/");

        Assert.Null(ReportComparer.Build(before, after, MB).Drive);
    }

    [Fact]
    public void SamePath_IgnoresTrailingSeparator()
    {
        var dir = Path.GetTempPath();

        Assert.True(ReportComparer.SamePath(dir, Path.TrimEndingDirectorySeparator(dir)));
        Assert.False(ReportComparer.SamePath(dir, Path.Combine(dir, "other")));
        if (OperatingSystem.IsWindows())
            Assert.True(ReportComparer.SamePath(dir.ToUpperInvariant(), dir.ToLowerInvariant()));
    }

    [Fact]
    public void RenderComparison_ShowsFreeSpaceTotalsTreeAndCategories()
    {
        var before = SaveAndLoad(Report(BeforeTree(), freeBytes: 500 * MB));
        var after = Report(Dir("/w", 0, Dir("/w/tmp", 0), Dir("/w/app", 0), Dir("/w/docs", 20 * MB)), freeBytes: 950 * MB);
        var output = new StringWriter();
        var renderer = new Renderer(new RenderOptions(NoColor: true), TestIO.Redirected(output));

        renderer.RenderComparison(ReportComparer.Build(before, after, MB), "before.json", sharesBlocks: true);

        var text = output.ToString();
        Assert.Contains("(before.json):", text);
        Assert.Contains("Free space on D:/", text);
        Assert.Contains("+450.0 MB", text);
        Assert.Contains("-450.0 MB  /w", text);
        Assert.Contains("-300.0 MB    app", text);
        Assert.Contains("-300.0 MB      node_modules  (deleted)", text);
        Assert.Contains("-150.0 MB      big.bin  (deleted)", text);
        Assert.Contains("node_modules  (1 -> 0 locations)", text);
        Assert.Contains("On ReFS", text);
        Assert.DoesNotContain("docs", text); // unchanged
    }

    [Fact]
    public void RenderComparison_NothingChanged_SaysSo()
    {
        var before = SaveAndLoad(Report(BeforeTree(), freeBytes: 500 * MB));
        var output = new StringWriter();
        var renderer = new Renderer(new RenderOptions(NoColor: true), TestIO.Redirected(output));

        renderer.RenderComparison(ReportComparer.Build(before, Report(BeforeTree(), 500 * MB), MB), "before.json");

        Assert.Contains("No folder or file changed by 1.0 MB or more.", output.ToString());
    }

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(1536, "+1.5 KB")]
    [InlineData(-1048576, "-1.0 MB")]
    public void FormatChange_HasASign(long change, string text)
    {
        Assert.Equal(text, Renderer.FormatChange(change));
    }
}
