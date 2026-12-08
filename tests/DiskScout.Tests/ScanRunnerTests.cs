namespace DiskScout.Tests;

public class ScanRunnerTests : IDisposable
{
    private readonly string _dir;

    public ScanRunnerTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "diskscout-runner-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(_dir, "node_modules", "pkg"));
        File.WriteAllBytes(Path.Combine(_dir, "node_modules", "pkg", "index.js"), new byte[3000]);
        File.WriteAllBytes(Path.Combine(_dir, "readme.txt"), new byte[100]);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    [Fact]
    public async Task Run_ReportsTreeAnalysisDriveAndCoverage()
    {
        var before = DateTimeOffset.Now;

        var report = await ScanRunner.RunAsync(_dir, new ScanSettings());

        Assert.Equal(_dir, report.Path);
        Assert.True(report.Complete);
        Assert.Equal(3100, report.Root.TotalSize);
        Assert.Equal(3100, report.Coverage.ScannedBytes);
        Assert.Null(report.Coverage.UsedBytes); // a folder, not a whole drive
        Assert.Contains(report.Analysis.SpaceWasters, w => w.Category == "node_modules");
        Assert.NotNull(report.Drive);
        Assert.True(report.StartedAt >= before.AddSeconds(-1));
        Assert.True(report.DirectoriesScanned >= 3);
    }

    [Fact]
    public async Task Run_ExcludedNames_AreNotRead()
    {
        var report = await ScanRunner.RunAsync(_dir, new ScanSettings(Exclude: ["node_modules"]));

        Assert.Equal(100, report.Root.TotalSize);
    }

    [Fact]
    public async Task Run_Cancelled_IsIncomplete()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var report = await ScanRunner.RunAsync(_dir, new ScanSettings(), cts.Token);

        Assert.False(report.Complete);
    }

    [Fact]
    public async Task Run_ReportsScanningStartAndEnd()
    {
        var states = new List<bool>();

        await ScanRunner.RunAsync(_dir, new ScanSettings(), scanningChanged: states.Add);

        Assert.Equal([true, false], states);
    }
}
