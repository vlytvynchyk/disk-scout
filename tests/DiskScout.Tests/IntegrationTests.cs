namespace DiskScout.Tests;

public class IntegrationTests : IDisposable
{
    private readonly string _tempDir;

    public IntegrationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "diskscout-test-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, true); } catch { }
    }

    private void CreateFile(string relativePath, int sizeBytes)
    {
        var fullPath = Path.Combine(_tempDir, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllBytes(fullPath, new byte[sizeBytes]);
    }

    [Fact]
    public async Task Scan_EmptyDirectory_ReturnsZeroSize()
    {
        var scanner = new Scanner();
        var root = await scanner.ScanAsync(_tempDir);

        Assert.Equal(0, root.TotalSize);
        Assert.Equal(0, root.FileCount);
    }

    [Fact]
    public async Task Scan_SingleFile_ReportsCorrectSize()
    {
        CreateFile("test.txt", 1024);

        var scanner = new Scanner();
        var root = await scanner.ScanAsync(_tempDir);

        Assert.Equal(1024, root.TotalSize);
        Assert.Equal(1, root.FileCount);
    }

    [Fact]
    public async Task Scan_NestedDirectories_SumsRecursively()
    {
        CreateFile("a/file1.txt", 100);
        CreateFile("a/b/file2.txt", 200);
        CreateFile("a/b/c/file3.txt", 300);

        var scanner = new Scanner();
        var root = await scanner.ScanAsync(_tempDir);

        Assert.Equal(600, root.TotalSize);
        Assert.Equal(3, root.FileCount);
        Assert.Equal(3, root.DirectoryCount); // a, a/b, a/b/c
    }

    [Fact]
    public async Task Scan_MaxDepth_LimitsTreeButNotTotals()
    {
        CreateFile("a/b/c/deep.txt", 100);
        CreateFile("a/b/c/d/deeper.txt", 50);
        CreateFile("a/top.txt", 10);

        var scanner = new Scanner(new ScanOptions(MaxDepth: 2));
        var root = await scanner.ScanAsync(_tempDir);

        // Nodes exist for root (depth 0), a (1) and b (2). Everything below b is added up into b.
        Assert.Equal(160, root.TotalSize);
        Assert.Equal(3, root.FileCount);
        Assert.Equal(4, root.DirectoryCount); // a, b, c, d

        var a = Assert.Single(root.Children);
        Assert.False(a.Truncated);
        var b = Assert.Single(a.Children, c => c.IsDirectory);
        Assert.True(b.Truncated);
        Assert.Empty(b.Children);
        Assert.Equal(150, b.TotalSize);
        Assert.Equal(150, b.FilesByExtension[".txt"]);
    }

    [Fact]
    public async Task Scan_DepthZero_StillCountsEverything()
    {
        CreateFile("a/b/file.txt", 100);
        CreateFile("x/file.txt", 20);

        var root = await new Scanner(new ScanOptions(MaxDepth: 0)).ScanAsync(_tempDir);

        Assert.Equal(120, root.TotalSize);
        Assert.All(root.Children, c => Assert.True(c.Truncated));
    }

    [Fact]
    public async Task Scan_MaxDepth_SummarizedSubtreeSkipsExcludedNames()
    {
        CreateFile("a/b/keep.txt", 100);
        CreateFile("a/b/node_modules/pkg/skip.txt", 1000);

        var exclude = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "node_modules" };
        var root = await new Scanner(new ScanOptions(MaxDepth: 1, ExcludeNames: exclude)).ScanAsync(_tempDir);

        Assert.Equal(100, root.TotalSize);
    }

    [Fact]
    public async Task Scan_FileExtensions_Tracked()
    {
        CreateFile("doc.txt", 100);
        CreateFile("pic.jpg", 200);
        CreateFile("doc2.txt", 300);

        var scanner = new Scanner();
        var root = await scanner.ScanAsync(_tempDir);

        Assert.Equal(400, root.FilesByExtension[".txt"]);
        Assert.Equal(200, root.FilesByExtension[".jpg"]);
    }

    [Fact]
    public async Task Scan_SortsBySize_LargestFirst()
    {
        CreateFile("small/file.txt", 100);
        CreateFile("large/file.txt", 10000);
        CreateFile("medium/file.txt", 1000);

        var scanner = new Scanner();
        var root = await scanner.ScanAsync(_tempDir);

        var dirs = root.Children.Where(c => c.IsDirectory).ToList();
        Assert.Equal("large", dirs[0].Name);
        Assert.Equal("medium", dirs[1].Name);
        Assert.Equal("small", dirs[2].Name);
    }

    [Fact]
    public async Task Scan_FullPipeline_ScanAnalyzeExport()
    {
        CreateFile("src/app.js", 500);
        CreateFile("node_modules/pkg/index.js", 1000);

        var scanner = new Scanner();
        var root = await scanner.ScanAsync(_tempDir);

        var analyzer = new SpaceAnalyzer(topFilesCount: 5);
        var result = analyzer.Analyze(root);

        // node_modules should be detected as a space waster
        Assert.Contains(result.SpaceWasters, w => w.Category == "node_modules");

        // Export to JSON should work
        using var writer = new StringWriter();
        Exporter.Export(ExportFormat.Json, writer, root, result);
        var json = writer.ToString();
        Assert.Contains("node_modules", json);
    }

    [Fact]
    public async Task Scan_ExcludeDirectories_SkipsThem()
    {
        CreateFile("src/app.js", 500);
        CreateFile("node_modules/pkg/index.js", 1000);
        CreateFile(".git/objects/pack", 2000);

        var exclude = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "node_modules", ".git" };
        var scanner = new Scanner(new ScanOptions(ExcludeNames: exclude));
        var root = await scanner.ScanAsync(_tempDir);

        // Only src/app.js should be counted
        Assert.Equal(500, root.TotalSize);
    }

    [Fact]
    public async Task Scan_NonExistentPath_MarksAccessDenied()
    {
        var scanner = new Scanner();
        var root = await scanner.ScanAsync(Path.Combine(_tempDir, "nonexistent"));

        Assert.True(root.AccessDenied);
        Assert.Equal(0, root.TotalSize);
    }

    [Fact]
    public async Task Scan_LargeFile_CountedOnce()
    {
        // Files of 100 MB and up become child nodes; their size must not also land in the folder's own size.
        const long big = 110L * 1024 * 1024;
        Directory.CreateDirectory(Path.Combine(_tempDir, "sub"));
        using (var fs = File.Create(Path.Combine(_tempDir, "sub", "big.bin")))
            fs.SetLength(big);
        CreateFile("small.txt", 1024);

        var scanner = new Scanner();
        var root = await scanner.ScanAsync(_tempDir);

        var sub = Assert.Single(root.Children, c => c.IsDirectory);
        Assert.Equal(big, sub.TotalSize);
        Assert.Equal(big, Assert.Single(sub.Children).TotalSize);
        Assert.Equal(big + 1024, root.TotalSize);
        Assert.Equal(2, root.FileCount);
    }

    [Fact]
    public async Task Scan_CancelledMidScan_ReturnsPartialResults()
    {
        for (int i = 0; i < 20; i++)
            CreateFile($"dir{i}/sub/file.txt", 100);

        using var cts = new CancellationTokenSource();
        var scanner = new Scanner();
        // Progress fires for the root before it recurses into its subdirectories: cancel right there.
        scanner.Progress += (_, _) => cts.Cancel();

        var root = await scanner.ScanAsync(_tempDir, cts.Token);

        Assert.True(cts.IsCancellationRequested);
        Assert.True(root.TotalSize < 20 * 100); // partial: the scan stopped before reading every file
    }

    [Fact]
    public async Task Scan_Cancellation_ReturnsPartialResults()
    {
        // Create many directories to ensure scan takes some time
        for (int i = 0; i < 50; i++)
            CreateFile($"dir{i}/file.txt", 100);

        using var cts = new CancellationTokenSource();
        var scanner = new Scanner();

        // Cancel immediately
        cts.Cancel();
        var root = await scanner.ScanAsync(_tempDir, cts.Token);

        // Should return without throwing, tree may be partial
        Assert.NotNull(root);
    }
}
