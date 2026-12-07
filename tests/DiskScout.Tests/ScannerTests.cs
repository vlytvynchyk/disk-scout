namespace DiskScout.Tests;

public class ScannerTests
{
    [Fact]
    public async Task ScanAsync_CurrentDirectory_ReturnsTree()
    {
        var scanner = new Scanner(new ScanOptions(MaxDepth: 2));
        var root = await scanner.ScanAsync(Directory.GetCurrentDirectory());

        Assert.True(root.IsDirectory);
        Assert.True(root.TotalSize > 0);
        Assert.True(scanner.DirectoriesScanned > 0);
    }

    [Fact]
    public async Task ScanAsync_WithCancellation_DoesNotThrow()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var scanner = new Scanner();
        var root = await scanner.ScanAsync(Directory.GetCurrentDirectory(), cts.Token);

        // Should return a root node even if cancelled immediately
        Assert.NotNull(root);
    }

    [Fact]
    public async Task ScanAsync_NonExistentPath_MarksAccessDenied()
    {
        var scanner = new Scanner();
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());

        var root = await scanner.ScanAsync(path);

        Assert.True(root.AccessDenied);
    }

    [Fact]
    public async Task ScanAsync_ReportsProgress()
    {
        // A folder of its own: --depth no longer limits how much is read, so scanning all of %TEMP%
        // would read everything in it.
        var dir = Path.Combine(Path.GetTempPath(), "diskscout-progress-" + Guid.NewGuid().ToString("N")[..8]);
        for (int i = 0; i < 5; i++)
            Directory.CreateDirectory(Path.Combine(dir, $"d{i}", "sub", "deeper"));
        try
        {
            int progressCount = 0;
            var scanner = new Scanner(new ScanOptions(MaxDepth: 2));
            scanner.Progress += (_, _) => Interlocked.Increment(ref progressCount);

            await scanner.ScanAsync(dir);

            Assert.True(progressCount > 0);
            Assert.Equal(16, scanner.DirectoriesScanned); // the root plus 15 folders, summarized ones included
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void GetFixedDrives_ReturnsAtLeastOne()
    {
        var drives = Scanner.GetFixedDrives().ToList();
        Assert.NotEmpty(drives);
        Assert.All(drives, d => Assert.True(Directory.Exists(d)));
    }
}
