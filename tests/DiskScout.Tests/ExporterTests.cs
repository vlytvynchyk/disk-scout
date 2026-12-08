using System.Text.Json;

namespace DiskScout.Tests;

public class ExporterTests
{
    private static (TreeNode Root, AnalysisResult Analysis) CreateTestData()
    {
        var root = new TreeNode
        {
            Name = "C:\\test",
            FullPath = "C:\\test",
            IsDirectory = true,
            OwnSize = 1000,
            Children =
            [
                new TreeNode
                {
                    Name = "docs",
                    FullPath = "C:\\test\\docs",
                    IsDirectory = true,
                    OwnSize = 500_000_000
                },
                new TreeNode
                {
                    Name = "big.zip",
                    FullPath = "C:\\test\\big.zip",
                    IsDirectory = false,
                    OwnSize = 200_000_000,
                    TotalSize = 200_000_000
                }
            ]
        };
        root.ComputeTotals();

        var analysis = new AnalysisResult(
            SpaceWasters: [new SpaceWaster("node_modules", "C:\\test\\node_modules", 300_000_000, "Node.js deps")],
            LargestFiles: [new LargestFile("C:\\test\\big.zip", 200_000_000)],
            FileTypeDistribution: new Dictionary<string, long> { [".zip"] = 200_000_000, [".txt"] = 1000 },
            Suggestions: [new CleanupSuggestion("node_modules", "Delete them", 300_000_000, "npx npkill")]
        );

        return (root, analysis);
    }

    [Fact]
    public void ExportJson_IsPlainAscii()
    {
        // Only ASCII survives a Windows console code page such as 437, and Windows PowerShell
        // decoding a program's output with it: other text must be \u escapes.
        var name = "Відео 'a' <b> & c";
        var root = new TreeNode { Name = "root", FullPath = "C:/root", IsDirectory = true };
        root.Children.Add(new TreeNode { Name = name, FullPath = $"C:/root/{name}", IsDirectory = true, OwnSize = 1000 });
        root.ComputeTotals();
        using var writer = new StringWriter();

        Exporter.Export(ExportFormat.Json, writer, root, new SpaceAnalyzer().Analyze(root));
        var json = writer.ToString();

        Assert.All(json, c => Assert.True(c < 128, $"non-ASCII character U+{(int)c:X4}"));
        Assert.Equal($"C:/root/{name}", JsonDocument.Parse(json).RootElement.GetProperty("topDirectories")[0].GetProperty("path").GetString());
    }

    [Fact]
    public void ExportJson_ProducesValidJson()
    {
        var (root, analysis) = CreateTestData();
        using var writer = new StringWriter();

        Exporter.Export(ExportFormat.Json, writer, root, analysis);
        var json = writer.ToString();

        Assert.False(string.IsNullOrWhiteSpace(json));

        // Should be valid JSON
        var doc = JsonDocument.Parse(json);
        var rootEl = doc.RootElement;

        Assert.Equal("C:\\test", rootEl.GetProperty("path").GetString());
        Assert.True(rootEl.GetProperty("totalSize").GetInt64() > 0);
        Assert.True(rootEl.GetProperty("topDirectories").GetArrayLength() > 0);
        Assert.True(rootEl.GetProperty("largestFiles").GetArrayLength() > 0);
        Assert.True(rootEl.GetProperty("fileTypes").GetArrayLength() > 0);
        Assert.True(rootEl.GetProperty("spaceWasters").GetArrayLength() > 0);
        Assert.True(rootEl.GetProperty("suggestions").GetArrayLength() > 0);
    }

    [Fact]
    public void ExportJson_IncludesAllFields()
    {
        var (root, analysis) = CreateTestData();
        using var writer = new StringWriter();

        Exporter.Export(ExportFormat.Json, writer, root, analysis);
        var doc = JsonDocument.Parse(writer.ToString());

        var suggestion = doc.RootElement.GetProperty("suggestions")[0];
        Assert.Equal("node_modules", suggestion.GetProperty("category").GetString());
        Assert.Equal("Delete them", suggestion.GetProperty("action").GetString());
        Assert.Equal(300_000_000, suggestion.GetProperty("potentialSavings").GetInt64());
        Assert.Equal("npx npkill", suggestion.GetProperty("command").GetString());
    }

    [Fact]
    public void ExportCsv_ProducesValidCsv()
    {
        var (root, analysis) = CreateTestData();
        using var writer = new StringWriter();

        Exporter.Export(ExportFormat.Csv, writer, root, analysis);
        var csv = writer.ToString();

        var lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("Type,Path,Size,Category", lines[0].TrimEnd('\r'));
        Assert.True(lines.Length > 1);
    }

    [Fact]
    public void ExportCsv_ContainsDirectoriesAndFiles()
    {
        var (root, analysis) = CreateTestData();
        using var writer = new StringWriter();

        Exporter.Export(ExportFormat.Csv, writer, root, analysis);
        var csv = writer.ToString();

        Assert.Contains("directory,", csv);
        Assert.Contains("file,", csv);
        Assert.Contains("waster,", csv);
    }

    [Fact]
    public void ExportCsv_EscapesCommasInPaths()
    {
        var root = new TreeNode
        {
            Name = "root",
            FullPath = "C:\\test,dir",
            IsDirectory = true,
            Children =
            [
                new TreeNode
                {
                    Name = "sub,folder",
                    FullPath = "C:\\test,dir\\sub,folder",
                    IsDirectory = true,
                    OwnSize = 100
                }
            ]
        };
        root.ComputeTotals();

        var analysis = new AnalysisResult([], [], new Dictionary<string, long>(), []);
        using var writer = new StringWriter();

        Exporter.Export(ExportFormat.Csv, writer, root, analysis);
        var csv = writer.ToString();

        // Path with comma should be quoted
        Assert.Contains("\"C:\\test,dir\\sub,folder\"", csv);
    }

    private static ScanReport CreateScanReport()
    {
        var (root, analysis) = CreateTestData();
        var drive = new DriveSnapshot("C:\\", "NTFS", 1_000_000_000_000, 400_000_000_000);
        var coverage = new CoverageReport(root.TotalSize, null, null, ["C:\\test\\locked"], Elevated: false, CloudOnlyBytes: 5000, DriveFormat: "NTFS");
        return new ScanReport("C:\\test", new ScanSettings(Depth: 7, Exclude: [".git"]), root, analysis, drive, coverage,
            new DateTimeOffset(2026, 12, 8, 9, 30, 0, TimeSpan.Zero), TimeSpan.FromMilliseconds(1234), 42, Complete: true);
    }

    private static JsonElement ExportScanReport(ScanReport report, ExportOptions? options = null)
    {
        using var writer = new StringWriter();
        Exporter.Export(ExportFormat.Json, writer, report, options);
        return JsonDocument.Parse(writer.ToString()).RootElement;
    }

    [Fact]
    public void ExportJson_V2_KeepsV1FieldsAndAddsVersionAndTool()
    {
        var json = ExportScanReport(CreateScanReport());

        Assert.Equal(2, json.GetProperty("schemaVersion").GetInt32());
        Assert.Equal("diskscout", json.GetProperty("tool").GetProperty("name").GetString());
        Assert.False(string.IsNullOrEmpty(json.GetProperty("tool").GetProperty("version").GetString()));

        // The version 1 fields, unchanged.
        foreach (var field in new[] { "path", "totalSize", "fileCount", "directoryCount", "topDirectories", "largestFiles", "fileTypes", "spaceWasters", "suggestions" })
            Assert.True(json.TryGetProperty(field, out _), $"missing v1 field {field}");
        Assert.Equal("C:\\test\\docs", json.GetProperty("topDirectories")[0].GetProperty("path").GetString());
    }

    [Fact]
    public void ExportJson_V2_HasScanDriveAndCoverage()
    {
        var json = ExportScanReport(CreateScanReport());

        var scan = json.GetProperty("scan");
        Assert.Equal("C:\\test", scan.GetProperty("path").GetString());
        Assert.Equal(1234, scan.GetProperty("durationMs").GetInt64());
        Assert.True(scan.GetProperty("complete").GetBoolean());
        Assert.False(scan.GetProperty("elevated").GetBoolean());
        Assert.Equal(7, scan.GetProperty("depth").GetInt32());
        Assert.Equal(".git", scan.GetProperty("excluded")[0].GetString());
        Assert.Equal(42, scan.GetProperty("directoriesScanned").GetInt64());

        var drive = json.GetProperty("drive");
        Assert.Equal("NTFS", drive.GetProperty("format").GetString());
        Assert.Equal(600_000_000_000, drive.GetProperty("usedBytes").GetInt64());

        var coverage = json.GetProperty("coverage");
        Assert.Equal(5000, coverage.GetProperty("cloudOnlyBytes").GetInt64());
        Assert.Equal(1, coverage.GetProperty("unreadableCount").GetInt32());
        Assert.Equal("C:\\test\\locked", coverage.GetProperty("unreadable")[0].GetString());
        Assert.False(coverage.TryGetProperty("usedBytes", out _)); // not a whole-drive scan
    }

    [Fact]
    public void ExportJson_TreeOverload_LeavesOutScanSections()
    {
        var (root, analysis) = CreateTestData();
        using var writer = new StringWriter();

        Exporter.Export(ExportFormat.Json, writer, root, analysis);
        var json = JsonDocument.Parse(writer.ToString()).RootElement;

        Assert.Equal(2, json.GetProperty("schemaVersion").GetInt32());
        Assert.False(json.TryGetProperty("scan", out _));
        Assert.False(json.TryGetProperty("drive", out _));
        Assert.False(json.TryGetProperty("coverage", out _));
    }

    [Fact]
    public void ExportJson_WastersAndSuggestions_HaveRuleIdKindAndAdmin()
    {
        var (root, _) = CreateTestData();
        var analysis = new AnalysisResult(
            SpaceWasters: [new SpaceWaster("Hibernation File", "C:\\hiberfil.sys", 200_000_000, "Hibernation") { Kind = WasterKind.Review }],
            LargestFiles: [],
            FileTypeDistribution: [],
            Suggestions: [new CleanupSuggestion("Hibernation File", "Turn it off", 200_000_000, "Run in PowerShell as Administrator: powercfg /h off")]);
        using var writer = new StringWriter();

        Exporter.Export(ExportFormat.Json, writer, root, analysis);
        var json = JsonDocument.Parse(writer.ToString()).RootElement;

        var waster = json.GetProperty("spaceWasters")[0];
        Assert.Equal("hibernation-file", waster.GetProperty("ruleId").GetString());
        Assert.Equal("review", waster.GetProperty("kind").GetString());
        Assert.Equal("Hibernation", waster.GetProperty("description").GetString());

        var suggestion = json.GetProperty("suggestions")[0];
        Assert.Equal("hibernation-file", suggestion.GetProperty("ruleId").GetString());
        Assert.Equal("reclaimable", suggestion.GetProperty("kind").GetString());
        Assert.True(suggestion.GetProperty("requiresAdmin").GetBoolean());
    }

    [Fact]
    public void ExportJson_ListsEveryWaster()
    {
        var (root, _) = CreateTestData();
        var wasters = Enumerable.Range(0, 40)
            .Select(i => new SpaceWaster("node_modules", $"C:\\p{i}\\node_modules", 1000 + i, "deps"))
            .ToList();
        using var writer = new StringWriter();

        Exporter.Export(ExportFormat.Json, writer, root, new AnalysisResult(wasters, [], [], []));
        var json = JsonDocument.Parse(writer.ToString()).RootElement;

        Assert.Equal(40, json.GetProperty("spaceWasters").GetArrayLength());
    }

    [Fact]
    public void ToJsonTree_StopsAtLevelsAndSumsSmallChildren()
    {
        var root = new TreeNode
        {
            Name = "root", FullPath = "R", IsDirectory = true,
            Children =
            [
                new TreeNode
                {
                    Name = "big", FullPath = "R/big", IsDirectory = true,
                    Children = [new TreeNode { Name = "inner", FullPath = "R/big/inner", IsDirectory = true, OwnSize = 5_000_000 }]
                },
                new TreeNode { Name = "small1", FullPath = "R/small1", IsDirectory = true, OwnSize = 10 },
                new TreeNode { Name = "small2", FullPath = "R/small2", IsDirectory = true, OwnSize = 20 },
                new TreeNode { Name = "locked", FullPath = "R/locked", IsDirectory = true, AccessDenied = true },
            ]
        };
        root.ComputeTotals();

        var tree = Exporter.ToJsonTree(root, levels: 1, minSize: 1000);

        Assert.Equal(5_000_030, tree.Size);
        Assert.Equal(["big", "locked"], tree.Children!.Select(c => c.Name));
        Assert.Equal(2, tree.OtherCount);
        Assert.Equal(30, tree.OtherSize);
        Assert.True(tree.Children![1].Denied);
        Assert.Null(tree.Children![0].Children); // level 1 only: no grandchildren
    }

    [Fact]
    public void ToJsonTree_LeavesOutDefaultFlags()
    {
        var file = new TreeNode { Name = "a.iso", FullPath = "R/a.iso", OwnSize = 200_000_000, TotalSize = 200_000_000 };
        var root = new TreeNode { Name = "R", FullPath = "R", IsDirectory = true, Children = [file] };
        root.ComputeTotals();

        var text = JsonSerializer.Serialize(Exporter.ToJsonTree(root, 3, 0), Exporter.JsonOptions);
        var json = JsonDocument.Parse(text).RootElement;

        Assert.False(json.TryGetProperty("denied", out _));
        Assert.False(json.TryGetProperty("truncated", out _));
        Assert.False(json.TryGetProperty("file", out _));
        Assert.True(json.GetProperty("children")[0].GetProperty("file").GetBoolean());
    }

    [Fact]
    public void ExportJson_ReadsBackWithJsonOptions()
    {
        var report = CreateScanReport();
        using var writer = new StringWriter();
        Exporter.Export(ExportFormat.Json, writer, report);

        var back = JsonSerializer.Deserialize<DiskScout.Report.JsonReport>(writer.ToString(), Exporter.JsonOptions)!;

        Assert.Equal(2, back.SchemaVersion);
        Assert.Equal(report.Root.TotalSize, back.TotalSize);
        Assert.Equal(400_000_000_000, back.Drive!.FreeBytes);
        Assert.Equal(WasterKind.Reclaimable, back.SpaceWasters[0].Kind);
        Assert.Equal("docs", back.Tree!.Children![0].Name);
    }

    [Theory]
    [InlineData("NuGet Cache", "nuget-cache")]
    [InlineData(".NET Build Output", "dotnet-build-output")]
    [InlineData("node_modules", "node-modules")]
    [InlineData("Browser/App Cache", "browser-app-cache")]
    [InlineData("WSL", "wsl")]
    public void RuleIds_FromCategory(string category, string id)
    {
        Assert.Equal(id, RuleIds.FromCategory(category));
    }

    [Fact]
    public void ExportNone_WritesNothing()
    {
        var (root, analysis) = CreateTestData();
        using var writer = new StringWriter();

        Exporter.Export(ExportFormat.None, writer, root, analysis);

        Assert.Equal("", writer.ToString());
    }
}
